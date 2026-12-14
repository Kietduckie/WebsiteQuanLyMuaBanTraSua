using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    /// <summary>
    /// Dịch vụ quản lý ưu đãi động (VOUCHER XXX), ví voucher (khách vãng lai & thành viên),
    /// kiểm tra/tiêu thụ voucher tại giỏ hàng & thanh toán, và kiểm tra cấu hình phương thức thanh toán.
    ///
    /// Quy tắc voucher động:
    ///   - Xoay vòng mỗi 5 phút theo đồng hồ UTC chuẩn của máy chủ.
    ///   - Phân phối:
    ///       80% cố định (bronze): 50% -> 5.000đ, 30% -> 8.000đ, 20% -> 10.000đ
    ///       20% phần trăm (silver): 50% -> 3%, 40% -> 4%, 10% -> 5%
    ///   - Không đặt điều kiện giá trị đơn tối thiểu (min_order_amount = 0).
    ///   - Định dạng mã: "VOUCHER XXX" (có 1 dấu cách, 3 ký tự A-Z / 0-9).
    ///   - Chỉ dùng được sau khi đã lưu vào ví, hiệu lực đúng 10 phút kể từ lúc lưu (kể cả qua đợt làm mới).
    /// </summary>
    public static class VoucherService
    {
        private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
        private static readonly object RngLock = new object();
        private static readonly RNGCryptoServiceProvider CryptoRng = new RNGCryptoServiceProvider();

        // ------------------------------------------------------------------ constants
        private const int OFFER_DURATION_MINUTES = 5;
        public const int SAVED_VALID_MINUTES = 10;
        private const string CODE_PREFIX = "VOUCHER ";
        private const string CODE_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"; // 36 chars => 36^3 = 46,656 codes

        public const string GuestSessionKey = "GuestVoucherKey";
        public const string GuestCookieName = "MilkTeaGuestKey";
        private static readonly Regex GuestKeyRegex = new Regex("^[a-f0-9]{32}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // 80% bronze (50% 5k, 30% 8k, 20% 10k) + 20% silver (50% 3%, 40% 4%, 10% 5%), min_order_amount = 0
        private static readonly (string Label, string Type, decimal Value, decimal MinOrder)[] Tiers =
        {
            ("bronze_5k",   "amount",  5000m,  0m), // 50% * 80% = 40%
            ("bronze_8k",   "amount",  8000m,  0m), // 30% * 80% = 24%
            ("bronze_10k",  "amount",  10000m, 0m), // 20% * 80% = 16%
            ("silver_3pct", "percent", 3m,     0m), // 50% * 20% = 10%
            ("silver_4pct", "percent", 4m,     0m), // 40% * 20% =  8%
            ("silver_5pct", "percent", 5m,     0m)  // 10% * 20% =  2%
        };

        private static readonly int[] CumulativeWeights = { 40, 64, 80, 90, 98, 100 };

        // ------------------------------------------------------------------ guest key helpers

        public static string GetExistingGuestKey(HttpContextBase httpContext)
        {
            if (httpContext == null) return null;

            string fromSession = httpContext.Session != null ? httpContext.Session[GuestSessionKey] as string : null;
            if (IsValidGuestKey(fromSession))
            {
                return fromSession.ToLowerInvariant();
            }

            string fromCookie = httpContext.Request != null && httpContext.Request.Cookies != null
                ? httpContext.Request.Cookies[GuestCookieName]?.Value
                : null;

            if (IsValidGuestKey(fromCookie))
            {
                string normalized = fromCookie.ToLowerInvariant();
                if (httpContext.Session != null)
                {
                    httpContext.Session[GuestSessionKey] = normalized;
                }
                return normalized;
            }

            return null;
        }

        public static string GetOrCreateGuestKey(HttpContextBase httpContext)
        {
            if (httpContext == null) return null;

            string existing = GetExistingGuestKey(httpContext);
            if (!string.IsNullOrEmpty(existing))
            {
                return existing;
            }

            string created = Guid.NewGuid().ToString("N").ToLowerInvariant();
            if (httpContext.Session != null)
            {
                httpContext.Session[GuestSessionKey] = created;
            }

            if (httpContext.Response != null && httpContext.Response.Cookies != null)
            {
                var cookie = new HttpCookie(GuestCookieName, created)
                {
                    HttpOnly = true,
                    Path = "/",
                    Expires = DateTime.UtcNow.AddDays(30),
                    SameSite = SameSiteMode.Lax
                };
                if (httpContext.Request != null && httpContext.Request.IsSecureConnection)
                {
                    cookie.Secure = true;
                }
                httpContext.Response.Cookies.Set(cookie);
            }

            return created;
        }

        public static void ClearGuestKey(HttpContextBase httpContext)
        {
            if (httpContext == null) return;

            if (httpContext.Session != null)
            {
                httpContext.Session.Remove(GuestSessionKey);
            }

            if (httpContext.Response != null && httpContext.Response.Cookies != null)
            {
                var expiredCookie = new HttpCookie(GuestCookieName, string.Empty)
                {
                    HttpOnly = true,
                    Path = "/",
                    Expires = DateTime.UtcNow.AddDays(-1)
                };
                httpContext.Response.Cookies.Set(expiredCookie);
            }
        }

        private static bool IsValidGuestKey(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && GuestKeyRegex.IsMatch(value.Trim());
        }

        // ------------------------------------------------------------------ RNG & UTC helpers

        internal static int NextUnbiasedInt(int exclusiveUpperBound)
        {
            if (exclusiveUpperBound <= 0)
                throw new ArgumentOutOfRangeException(nameof(exclusiveUpperBound));
            if (exclusiveUpperBound == 1)
                return 0;

            const ulong fullRange = 1UL << 32;
            ulong bound = (ulong)exclusiveUpperBound;
            ulong maxValid = fullRange - (fullRange % bound);
            byte[] buf = new byte[4];

            while (true)
            {
                lock (RngLock)
                {
                    CryptoRng.GetBytes(buf);
                }

                uint value = BitConverter.ToUInt32(buf, 0);
                if (value < maxValid)
                {
                    return (int)(value % bound);
                }
            }
        }

        internal static string GenerateAlphaNumSuffix(int length)
        {
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                sb.Append(CODE_CHARS[NextUnbiasedInt(CODE_CHARS.Length)]);
            }
            return sb.ToString();
        }

        public static DateTime AsUtc(DateTime dt)
        {
            return dt.Kind == DateTimeKind.Utc
                ? dt
                : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }

        internal static bool IsSchemaMissingException(Exception ex)
        {
            Exception cur = ex;
            while (cur != null)
            {
                if (cur is SqlException sqlEx && (sqlEx.Number == 208 || sqlEx.Number == 207))
                {
                    return true;
                }
                cur = cur.InnerException;
            }
            return false;
        }

        internal static bool HasVoucherSchema(QuanLyMuaBanTraSuaEntities db)
        {
            if (db == null) return false;
            try
            {
                int ok = db.Database.SqlQuery<int>(
                    @"SELECT CASE
                        WHEN OBJECT_ID('dbo.dynamic_voucher_offers', 'U') IS NOT NULL
                         AND OBJECT_ID('dbo.user_vouchers', 'U') IS NOT NULL
                         AND COL_LENGTH('dbo.user_vouchers', 'guest_key') IS NOT NULL
                         AND COL_LENGTH('dbo.user_vouchers', 'dynamic_offer_id') IS NOT NULL
                        THEN 1 ELSE 0 END").FirstOrDefault();
                return ok == 1;
            }
            catch
            {
                return false;
            }
        }

        internal static void AcquireTransactionAppLock(QuanLyMuaBanTraSuaEntities db, string lockResource)
        {
            db.Database.ExecuteSqlCommand(
                @"DECLARE @lockRes INT;
                  EXEC @lockRes = sp_getapplock @Resource = @p0, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
                  IF @lockRes < 0 THROW 50001, 'Could not acquire application lock.', 1;",
                lockResource);
        }

        internal static bool IsCodeInLiveUse(QuanLyMuaBanTraSuaEntities db, string candidateCode, DateTime nowUtc)
        {
            int liveOffers = db.Database.SqlQuery<int>(
                "SELECT COUNT(1) FROM dynamic_voucher_offers WHERE code = @p0 AND expires_at > @p1",
                candidateCode, nowUtc).FirstOrDefault();
            if (liveOffers > 0) return true;

            int liveWallet = db.Database.SqlQuery<int>(
                "SELECT COUNT(1) FROM user_vouchers WHERE dynamic_code = @p0 AND used_at IS NULL AND expires_at > @p1",
                candidateCode, nowUtc).FirstOrDefault();
            if (liveWallet > 0) return true;

            string upper = candidateCode.ToUpperInvariant();
            if (db.promotions.Any(p => p.code.ToUpper() == upper)) return true;

            return false;
        }

        // ------------------------------------------------------------------ Dynamic Offer

        /// <summary>
        /// Lấy offer hiện tại theo đồng hồ UTC (tạo mới nguyên tử nếu hết hạn).
        /// Nếu DB chưa migrate, trả về IsAvailable = false (không tạo offer giả).
        /// </summary>
        public static DynamicOfferDto GetOrCreateCurrentOffer(QuanLyMuaBanTraSuaEntities db)
        {
            if (db == null || !HasVoucherSchema(db))
            {
                return DynamicOfferDto.Unavailable("Tính năng ưu đãi voucher hiện chưa khả dụng.");
            }

            try
            {
                DateTime nowUtc = DateTime.UtcNow;

                var active = db.Database.SqlQuery<DynamicOfferRow>(
                    @"SELECT TOP 1 id, code, discount_type, discount_value, min_order_amount, tier_label, expires_at
                      FROM dynamic_voucher_offers
                      WHERE expires_at > @p0
                      ORDER BY expires_at DESC, id DESC",
                    nowUtc).FirstOrDefault();

                if (active != null)
                {
                    return MapOfferDto(active, nowUtc);
                }

                using (var txn = db.Database.BeginTransaction())
                {
                    try
                    {
                        AcquireTransactionAppLock(db, "DynamicVoucherOfferCreate");
                        nowUtc = DateTime.UtcNow;

                        active = db.Database.SqlQuery<DynamicOfferRow>(
                            @"SELECT TOP 1 id, code, discount_type, discount_value, min_order_amount, tier_label, expires_at
                              FROM dynamic_voucher_offers
                              WHERE expires_at > @p0
                              ORDER BY expires_at DESC, id DESC",
                            nowUtc).FirstOrDefault();

                        if (active != null)
                        {
                            txn.Commit();
                            return MapOfferDto(active, nowUtc);
                        }

                        var tier = RollTier();
                        string code = GenerateUniqueDynamicCode(db, nowUtc);
                        DateTime expiresAtUtc = nowUtc.AddMinutes(OFFER_DURATION_MINUTES);

                        db.Database.ExecuteSqlCommand(
                            @"INSERT INTO dynamic_voucher_offers (code, discount_type, discount_value, min_order_amount, tier_label, created_at, expires_at)
                              VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)",
                            code, tier.Type, tier.Value, tier.MinOrder, tier.Label, nowUtc, expiresAtUtc);

                        txn.Commit();

                        return new DynamicOfferDto
                        {
                            IsAvailable = true,
                            Code = code,
                            DiscountType = tier.Type,
                            DiscountValue = tier.Value,
                            MinOrderAmount = tier.MinOrder,
                            TierLabel = tier.Label,
                            ExpiresAt = expiresAtUtc,
                            SecondsRemaining = OFFER_DURATION_MINUTES * 60
                        };
                    }
                    catch
                    {
                        txn.Rollback();
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                if (IsSchemaMissingException(ex))
                {
                    return DynamicOfferDto.Unavailable("Tính năng ưu đãi voucher hiện chưa khả dụng.");
                }
                return DynamicOfferDto.Unavailable("Không thể tải ưu đãi lúc này. Vui lòng thử lại sau.");
            }
        }

        private static (string Label, string Type, decimal Value, decimal MinOrder) RollTier()
        {
            int roll = NextUnbiasedInt(100);
            for (int i = 0; i < CumulativeWeights.Length; i++)
            {
                if (roll < CumulativeWeights[i])
                    return Tiers[i];
            }
            return Tiers[Tiers.Length - 1];
        }

        private static string GenerateUniqueDynamicCode(QuanLyMuaBanTraSuaEntities db, DateTime nowUtc)
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                string candidate = CODE_PREFIX + GenerateAlphaNumSuffix(3);
                if (!IsCodeInLiveUse(db, candidate, nowUtc))
                {
                    return candidate;
                }
            }
            throw new InvalidOperationException("Unable to allocate unique voucher code.");
        }

        // ------------------------------------------------------------------ Save Offer

        /// <summary>
        /// Lưu offer hiện tại vào ví của người dùng hoặc khách vãng lai.
        /// Idempotent theo chủ sở hữu + đợt offer; hiệu lực đúng 10 phút UTC kể từ lần lưu đầu tiên.
        /// </summary>
        public static SaveOfferResult SaveOffer(
            QuanLyMuaBanTraSuaEntities db,
            int? userId,
            string guestKey,
            string rawCode,
            int? offerId = null)
        {
            if (db == null || !HasVoucherSchema(db))
            {
                return SaveOfferResult.Unavailable("Tính năng lưu voucher hiện chưa khả dụng.");
            }

            if (!userId.HasValue && !IsValidGuestKey(guestKey))
            {
                return SaveOfferResult.Fail("Không xác định được phiên lưu mã.");
            }

            string code = NormalizeVoucherCode(rawCode);
            if (string.IsNullOrEmpty(code))
            {
                return SaveOfferResult.Fail("Mã ưu đãi không hợp lệ.");
            }

            string ownerLock = WalletOwnerLock(userId, guestKey);

            try
            {
                using (var txn = db.Database.BeginTransaction())
                {
                    try
                    {
                        AcquireTransactionAppLock(db, ownerLock);
                        DateTime nowUtc = DateTime.UtcNow;

                        // 1. Check active offer first (most recent matching code that hasn't expired)
                        var activeOffer = db.Database.SqlQuery<DynamicOfferRow>(
                            @"SELECT TOP 1 id, code, discount_type, discount_value, min_order_amount, tier_label, expires_at
                              FROM dynamic_voucher_offers
                              WHERE code = @p0 AND expires_at > @p1 AND (@offerId IS NULL OR id = @offerId)
                              ORDER BY id DESC",
                            new SqlParameter("@p0", code), new SqlParameter("@p1", nowUtc),
                            new SqlParameter("@offerId", SqlDbType.Int) { Value = (object)offerId ?? DBNull.Value }).FirstOrDefault();

                        // 2. Check existing wallet row for this owner (either matching activeOffer.id OR still live)
                        UserVoucherRow existing = FindOwnerVoucherForSave(db, userId, guestKey, code, activeOffer?.id, nowUtc);
                        if (existing != null)
                        {
                            DateTime existingExpiryUtc = AsUtc(existing.expires_at);
                            txn.Commit();

                            if (existing.used_at.HasValue)
                            {
                                return new SaveOfferResult
                                {
                                    Success = false,
                                    AlreadySaved = true,
                                    ExpiresAt = existingExpiryUtc,
                                    VoucherCode = code,
                                    Message = "Bạn đã sử dụng mã ưu đãi này rồi."
                                };
                            }

                            if (existingExpiryUtc <= nowUtc)
                                return SaveOfferResult.Fail("Mã đã lưu này đã hết hạn.");

                            return new SaveOfferResult
                            {
                                Success = true,
                                AlreadySaved = true,
                                ExpiresAt = existingExpiryUtc,
                                VoucherCode = code,
                                Message = "Mã đã được lưu trong ví của bạn."
                            };
                        }

                        if (activeOffer == null)
                        {
                            txn.Commit();
                            return SaveOfferResult.Fail("Ưu đãi này đã hết hạn hoặc không còn hiệu lực.");
                        }

                        DateTime savedAtUtc = nowUtc;
                        DateTime expiresAtUtc = savedAtUtc.AddMinutes(SAVED_VALID_MINUTES);

                        db.Database.ExecuteSqlCommand(
                            @"INSERT INTO user_vouchers
                                (user_id, guest_key, dynamic_offer_id, dynamic_code, discount_type, discount_value, min_order_amount, source, saved_at, expires_at)
                              VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, 'dynamic', @p7, @p8)",
                            new SqlParameter("@p0", SqlDbType.Int) { Value = (object)userId ?? DBNull.Value },
                            new SqlParameter("@p1", SqlDbType.NVarChar, 64) { Value = userId.HasValue ? (object)DBNull.Value : guestKey },
                            new SqlParameter("@p2", activeOffer.id),
                            new SqlParameter("@p3", code),
                            new SqlParameter("@p4", activeOffer.discount_type),
                            new SqlParameter("@p5", activeOffer.discount_value),
                            new SqlParameter("@p6", activeOffer.min_order_amount),
                            new SqlParameter("@p7", savedAtUtc),
                            new SqlParameter("@p8", expiresAtUtc));

                        txn.Commit();

                        return new SaveOfferResult
                        {
                            Success = true,
                            AlreadySaved = false,
                            ExpiresAt = expiresAtUtc,
                            VoucherCode = code,
                            Message = $"Đã lưu mã {code} vào ví! Hiệu lực trong {SAVED_VALID_MINUTES} phút."
                        };
                    }
                    catch
                    {
                        txn.Rollback();
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                if (IsSchemaMissingException(ex))
                {
                    return SaveOfferResult.Unavailable("Tính năng lưu voucher hiện chưa khả dụng.");
                }
                return SaveOfferResult.Fail("Không thể lưu mã ưu đãi lúc này. Vui lòng thử lại.");
            }
        }

        public static SaveOfferResult SavePromotion(
            QuanLyMuaBanTraSuaEntities db, int? userId, string guestKey, int promotionId)
        {
            if (!HasVoucherSchema(db))
                return SaveOfferResult.Unavailable("Tính năng lưu voucher hiện chưa khả dụng.");

            if (!userId.HasValue && !IsValidGuestKey(guestKey))
                return SaveOfferResult.Fail("Không xác định được phiên lưu mã.");

            try
            {
                using (var txn = db.Database.BeginTransaction())
                {
                    AcquireTransactionAppLock(db, WalletOwnerLock(userId, guestKey));
                    var promotion = db.promotions.AsNoTracking().SingleOrDefault(p => p.id == promotionId);
                    if (promotion == null)
                        return SaveOfferResult.Fail("Mã khuyến mãi không còn tồn tại.");

                    var preview = PromotionService.PreviewPromotion(db, promotion.code, promotion.min_order_amount,
                        promotionId: promotionId);
                    if (!preview.IsValid)
                        return SaveOfferResult.Fail(preview.Message);

                    var existing = db.Database.SqlQuery<UserVoucherRow>(
                        @"SELECT TOP 1 id, dynamic_code, promotion_id, discount_type, discount_value,
                                       min_order_amount, source, expires_at, used_at, used_order_id
                          FROM user_vouchers
                          WHERE ((@userId IS NOT NULL AND user_id = @userId)
                              OR (@userId IS NULL AND user_id IS NULL AND guest_key = @guestKey))
                            AND promotion_id = @promotionId
                          ORDER BY CASE WHEN used_at IS NULL THEN 1 ELSE 0 END, id",
                        OwnerIdParameter(userId), GuestKeyParameter(guestKey),
                        new SqlParameter("@promotionId", promotionId)).FirstOrDefault();

                    if (existing?.used_at != null)
                        return SaveOfferResult.Fail("Bạn đã sử dụng mã khuyến mãi này rồi.");

                    DateTime expiresAt = PromotionExpiryUtc(preview.Promotion.end_date);
                    string code = preview.Code;
                    if (existing == null)
                    {
                        db.Database.ExecuteSqlCommand(
                            @"INSERT INTO user_vouchers
                                  (user_id, guest_key, promotion_id, dynamic_code, discount_type,
                                   discount_value, min_order_amount, source, saved_at, expires_at)
                              VALUES (@userId, @guestKey, @promotionId, @code, @type, 0, 0, 'admin', @savedAt, @expiresAt)",
                            OwnerIdParameter(userId), GuestKeyParameter(userId.HasValue ? null : guestKey),
                            new SqlParameter("@promotionId", promotionId),
                            new SqlParameter("@code", code), new SqlParameter("@type", preview.DiscountType),
                            new SqlParameter("@savedAt", DateTime.UtcNow), new SqlParameter("@expiresAt", expiresAt));
                    }

                    txn.Commit();
                    return new SaveOfferResult
                    {
                        Success = true,
                        AlreadySaved = existing != null,
                        VoucherCode = code,
                        ExpiresAt = expiresAt,
                        Message = existing == null ? "Đã lưu mã khuyến mãi vào ví." : "Mã đã được lưu trong ví của bạn."
                    };
                }
            }
            catch (Exception ex)
            {
                if (IsSchemaMissingException(ex))
                    return SaveOfferResult.Unavailable("Tính năng lưu voucher hiện chưa khả dụng.");
                return SaveOfferResult.Fail("Không thể lưu mã khuyến mãi lúc này. Vui lòng thử lại.");
            }
        }

        private static DateTime PromotionExpiryUtc(DateTime endDate)
        {
            return endDate.Date == DateTime.MaxValue.Date
                ? DateTime.SpecifyKind(endDate.Date, DateTimeKind.Utc)
                : endDate.Date.AddDays(1).ToUniversalTime();
        }

        private static string WalletOwnerLock(int? userId, string guestKey)
        {
            return userId.HasValue ? $"VoucherWallet_U_{userId.Value}" : $"VoucherWallet_G_{guestKey}";
        }

        private static SqlParameter OwnerIdParameter(int? userId)
        {
            return new SqlParameter("@userId", SqlDbType.Int) { Value = (object)userId ?? DBNull.Value };
        }

        private static SqlParameter GuestKeyParameter(string guestKey)
        {
            return new SqlParameter("@guestKey", SqlDbType.NVarChar, 64) { Value = (object)guestKey ?? DBNull.Value };
        }

        private static UserVoucherRow FindOwnerVoucherForSave(
            QuanLyMuaBanTraSuaEntities db,
            int? userId,
            string guestKey,
            string code,
            int? activeOfferId,
            DateTime nowUtc)
        {
            if (userId.HasValue)
            {
                if (activeOfferId.HasValue)
                {
                    return db.Database.SqlQuery<UserVoucherRow>(
                        @"SELECT TOP 1 id, dynamic_code, promotion_id, discount_type, discount_value, min_order_amount, source, expires_at, used_at, used_order_id
                          FROM user_vouchers
                          WHERE user_id = @p0
                            AND (dynamic_offer_id = @p1 OR (dynamic_code = @p2 AND used_at IS NULL AND expires_at > @p3))
                          ORDER BY id DESC",
                        userId.Value, activeOfferId.Value, code, nowUtc).FirstOrDefault();
                }

                return db.Database.SqlQuery<UserVoucherRow>(
                    @"SELECT TOP 1 id, dynamic_code, promotion_id, discount_type, discount_value, min_order_amount, source, expires_at, used_at, used_order_id
                      FROM user_vouchers
                      WHERE user_id = @p0 AND dynamic_code = @p1 AND used_at IS NULL AND expires_at > @p2
                      ORDER BY id DESC",
                    userId.Value, code, nowUtc).FirstOrDefault();
            }

            if (activeOfferId.HasValue)
            {
                return db.Database.SqlQuery<UserVoucherRow>(
                    @"SELECT TOP 1 id, dynamic_code, promotion_id, discount_type, discount_value, min_order_amount, source, expires_at, used_at, used_order_id
                      FROM user_vouchers
                      WHERE guest_key = @p0 AND user_id IS NULL
                        AND (dynamic_offer_id = @p1 OR (dynamic_code = @p2 AND used_at IS NULL AND expires_at > @p3))
                      ORDER BY id DESC",
                    guestKey, activeOfferId.Value, code, nowUtc).FirstOrDefault();
            }

            return db.Database.SqlQuery<UserVoucherRow>(
                @"SELECT TOP 1 id, dynamic_code, promotion_id, discount_type, discount_value, min_order_amount, source, expires_at, used_at, used_order_id
                  FROM user_vouchers
                  WHERE guest_key = @p0 AND user_id IS NULL AND dynamic_code = @p1 AND used_at IS NULL AND expires_at > @p2
                  ORDER BY id DESC",
                guestKey, code, nowUtc).FirstOrDefault();
        }

        // ------------------------------------------------------------------ Merge guest wallet on login

        public static void MergeGuestVouchersOnLogin(QuanLyMuaBanTraSuaEntities db, HttpContextBase httpContext, int userId)
        {
            string guestKey = GetExistingGuestKey(httpContext);
            if (string.IsNullOrEmpty(guestKey)) return;

            if (db == null || !HasVoucherSchema(db))
            {
                ClearGuestKey(httpContext);
                return;
            }

            try
            {
                using (var txn = db.Database.BeginTransaction())
                {
                    try
                    {
                        AcquireTransactionAppLock(db, WalletOwnerLock(userId, null));
                        AcquireTransactionAppLock(db, WalletOwnerLock(null, guestKey));
                        DateTime nowUtc = DateTime.UtcNow;

                        var guestRows = db.Database.SqlQuery<GuestVoucherMergeRow>(
                            @"SELECT id, promotion_id, dynamic_offer_id, dynamic_code, used_at, expires_at
                              FROM user_vouchers
                              WHERE guest_key = @p0 AND user_id IS NULL
                              ORDER BY id ASC",
                            guestKey).ToList();

                        foreach (var g in guestRows)
                        {
                            bool duplicateExists = false;

                            if (g.promotion_id.HasValue)
                            {
                                duplicateExists = db.Database.SqlQuery<int>(
                                    "SELECT COUNT(1) FROM user_vouchers WHERE user_id = @p0 AND promotion_id = @p1",
                                    userId, g.promotion_id.Value).Single() > 0;
                            }
                            else if (g.dynamic_offer_id.HasValue)
                            {
                                int cnt = db.Database.SqlQuery<int>(
                                    "SELECT COUNT(1) FROM user_vouchers WHERE user_id = @p0 AND dynamic_offer_id = @p1",
                                    userId, g.dynamic_offer_id.Value).FirstOrDefault();
                                duplicateExists = cnt > 0;
                            }

                            if (!duplicateExists && !g.promotion_id.HasValue && !string.IsNullOrEmpty(g.dynamic_code) &&
                                !g.used_at.HasValue && AsUtc(g.expires_at) > nowUtc)
                            {
                                int cntLive = db.Database.SqlQuery<int>(
                                    "SELECT COUNT(1) FROM user_vouchers WHERE user_id = @p0 AND promotion_id IS NULL AND dynamic_code = @p1 AND used_at IS NULL AND expires_at > @p2",
                                    userId, g.dynamic_code, nowUtc).FirstOrDefault();
                                duplicateExists = cntLive > 0;
                            }

                            if (duplicateExists)
                            {
                                db.Database.ExecuteSqlCommand(
                                    "DELETE FROM user_vouchers WHERE id = @p0 AND user_id IS NULL",
                                    g.id);
                            }
                            else
                            {
                                db.Database.ExecuteSqlCommand(
                                    "UPDATE user_vouchers SET user_id = @p0, guest_key = NULL WHERE id = @p1 AND user_id IS NULL",
                                    userId, g.id);
                            }
                        }

                        txn.Commit();
                    }
                    catch
                    {
                        txn.Rollback();
                        throw;
                    }
                }
            }
            catch
            {
                // Keep login resilient even if merge fails
            }
            finally
            {
                ClearGuestKey(httpContext);
            }
        }

        // ------------------------------------------------------------------ Wallet Retrieval

        public static List<WalletVoucherDto> GetWallet(QuanLyMuaBanTraSuaEntities db, int? userId, string guestKey, out bool isUnavailable)
        {
            isUnavailable = false;
            if (db == null || !HasVoucherSchema(db))
            {
                isUnavailable = true;
                return new List<WalletVoucherDto>();
            }

            if (!userId.HasValue && !IsValidGuestKey(guestKey))
            {
                return new List<WalletVoucherDto>();
            }

            try
            {
                DateTime today = DateTime.Today;
                var rows = db.Database.SqlQuery<WalletVoucherDto>(
                    @"SELECT w.id AS Id, w.promotion_id AS PromotionId, w.dynamic_offer_id AS DynamicOfferId,
                             COALESCE(p.code, w.dynamic_code) AS Code,
                             COALESCE(p.discount_type, w.discount_type) AS DiscountType,
                             COALESCE(p.discount_value, w.discount_value) AS DiscountValue,
                             COALESCE(p.min_order_amount, w.min_order_amount) AS MinOrderAmount,
                             p.max_discount_amount AS MaxDiscountAmount, p.end_date AS PromotionEndDate,
                             w.expires_at AS ExpiresAt, w.source AS Source
                      FROM user_vouchers w
                      LEFT JOIN promotions p ON p.id = w.promotion_id
                      WHERE ((@userId IS NOT NULL AND w.user_id = @userId)
                          OR (@userId IS NULL AND w.user_id IS NULL AND w.guest_key = @guestKey))
                        AND w.used_at IS NULL AND w.used_order_id IS NULL
                        AND ((w.promotion_id IS NULL AND w.expires_at > @nowUtc)
                          OR (p.status = 1 AND p.start_date < @tomorrow AND p.end_date >= @today
                              AND (p.usage_limit IS NULL OR p.used_count < p.usage_limit)))",
                    OwnerIdParameter(userId), GuestKeyParameter(guestKey),
                    new SqlParameter("@nowUtc", DateTime.UtcNow),
                    new SqlParameter("@today", today), new SqlParameter("@tomorrow", today.AddDays(1))).ToList();

                foreach (var row in rows)
                {
                    row.ExpiresAt = row.PromotionEndDate.HasValue
                        ? PromotionExpiryUtc(row.PromotionEndDate.Value)
                        : AsUtc(row.ExpiresAt);
                }

                return rows.OrderBy(row => row.ExpiresAt).ThenByDescending(row => row.Id).ToList();
            }
            catch (Exception ex)
            {
                if (IsSchemaMissingException(ex))
                {
                    isUnavailable = true;
                }
                return new List<WalletVoucherDto>();
            }
        }

        public static List<WalletVoucherDto> GetWallet(QuanLyMuaBanTraSuaEntities db, int? userId, string guestKey)
        {
            return GetWallet(db, userId, guestKey, out _);
        }

        // ------------------------------------------------------------------ Preview & Apply (Wallet + Admin Promotions)

        public static WalletPreviewResult PreviewWalletVoucher(
            QuanLyMuaBanTraSuaEntities db,
            int? userId,
            string guestKey,
            string rawCode,
            decimal subtotal)
        {
            var result = CheckSavedVoucher(db, userId, guestKey, rawCode, subtotal, consumePromotion: false);
            if (!result.IsValid)
                return WalletPreviewResult.Fail(result.Message);

            return new WalletPreviewResult
            {
                Success = true,
                WalletVoucherId = result.WalletVoucherId.Value,
                Code = result.Code,
                DiscountType = result.DiscountType,
                DiscountAmount = result.DiscountAmount,
                TotalAfterDiscount = result.TotalAfterDiscount,
                ExpiresAt = result.ExpiresAt,
                Message = result.Message
            };
        }

        public static UnifiedVoucherResult PreviewCartOrCheckoutVoucher(
            QuanLyMuaBanTraSuaEntities db, int? userId, string guestKey, string rawCode, decimal subtotal)
        {
            return CheckSavedVoucher(db, userId, guestKey, rawCode, subtotal, consumePromotion: false);
        }

        // Checkout holds the wallet row until the order and voucher consumption commit together.
        public static UnifiedVoucherResult PrepareAndLockVoucherInTransaction(
            QuanLyMuaBanTraSuaEntities db, int userId, string rawCode, decimal subtotal)
        {
            return CheckSavedVoucher(db, userId, null, rawCode, subtotal, consumePromotion: true);
        }

        private static UnifiedVoucherResult CheckSavedVoucher(
            QuanLyMuaBanTraSuaEntities db, int? userId, string guestKey, string rawCode, decimal subtotal, bool consumePromotion)
        {
            decimal safeSubtotal = Math.Max(0m, subtotal);
            string code = NormalizeVoucherCode(rawCode);
            if (string.IsNullOrEmpty(code))
                return UnifiedVoucherResult.Invalid(safeSubtotal, "Vui lòng chọn voucher đã lưu.");

            if (!HasVoucherSchema(db))
                return UnifiedVoucherResult.Invalid(safeSubtotal, "Tính năng ví voucher hiện chưa khả dụng.");

            DateTime nowUtc = DateTime.UtcNow;
            try
            {
                var row = FindOwnerVoucherForUse(db, userId, guestKey, code, nowUtc, consumePromotion);
                if (row == null)
                    return UnifiedVoucherResult.Invalid(safeSubtotal, $"Mã \"{code}\" chưa được lưu vào ví của bạn.");

                if (row.used_at.HasValue || row.used_order_id.HasValue)
                    return UnifiedVoucherResult.Invalid(safeSubtotal, $"Mã \"{code}\" đã được sử dụng.");

                if (row.promotion_id.HasValue)
                {
                    var promo = consumePromotion
                        ? PromotionService.ApplyPromotionInTransaction(db, code, safeSubtotal, promotionId: row.promotion_id)
                        : PromotionService.PreviewPromotion(db, code, safeSubtotal, promotionId: row.promotion_id);
                    if (!promo.IsValid)
                        return UnifiedVoucherResult.Invalid(safeSubtotal, promo.Message);

                    return new UnifiedVoucherResult
                    {
                        IsValid = true,
                        IsWalletVoucher = true,
                        WalletVoucherId = row.id,
                        PromotionId = promo.PromotionId,
                        Code = promo.Code,
                        DiscountType = promo.DiscountType,
                        Subtotal = promo.Subtotal,
                        DiscountAmount = promo.DiscountAmount,
                        TotalAfterDiscount = promo.TotalAfterDiscount,
                        ExpiresAt = PromotionExpiryUtc(promo.Promotion.end_date),
                        Message = promo.Message
                    };
                }

                if (AsUtc(row.expires_at) <= nowUtc)
                    return UnifiedVoucherResult.Invalid(safeSubtotal, $"Mã \"{code}\" đã hết hạn.");

                if (safeSubtotal < row.min_order_amount)
                    return UnifiedVoucherResult.Invalid(safeSubtotal,
                        $"Đơn hàng cần tối thiểu {row.min_order_amount.ToString("N0", Vi)} ₫ để dùng mã \"{code}\".");

                decimal discount = CalculateDiscount(row.discount_type, row.discount_value, safeSubtotal);
                return new UnifiedVoucherResult
                {
                    IsValid = true,
                    IsWalletVoucher = true,
                    WalletVoucherId = row.id,
                    Code = code,
                    DiscountType = row.discount_type,
                    Subtotal = safeSubtotal,
                    DiscountAmount = discount,
                    TotalAfterDiscount = safeSubtotal - discount,
                    ExpiresAt = AsUtc(row.expires_at),
                    Message = $"Áp dụng mã {code} thành công, giảm {discount.ToString("N0", Vi)} ₫."
                };
            }
            catch (Exception ex) when (!consumePromotion || IsSchemaMissingException(ex))
            {
                return UnifiedVoucherResult.Invalid(safeSubtotal, "Không thể kiểm tra voucher lúc này. Vui lòng thử lại.");
            }
        }

        public static bool ConsumeLockedWalletVoucherInTransaction(
            QuanLyMuaBanTraSuaEntities db, int userId, int walletVoucherId, int orderId)
        {
            int rows = db.Database.ExecuteSqlCommand(
                @"UPDATE user_vouchers
                  SET used_at = @p0, used_order_id = @p1
                  WHERE id = @p2 AND user_id = @p3
                    AND used_at IS NULL AND used_order_id IS NULL
                    AND (promotion_id IS NOT NULL OR expires_at > @p0)",
                DateTime.UtcNow, orderId, walletVoucherId, userId);

            return rows == 1;
        }

        private static UserVoucherRow FindOwnerVoucherForUse(
            QuanLyMuaBanTraSuaEntities db,
            int? userId,
            string guestKey,
            string code,
            DateTime nowUtc,
            bool lockForUpdate)
        {
            if (!userId.HasValue && !IsValidGuestKey(guestKey))
                return null;

            string hint = lockForUpdate ? " WITH (UPDLOCK, ROWLOCK)" : string.Empty;
            return db.Database.SqlQuery<UserVoucherRow>(
                $@"SELECT TOP 1 w.id, w.dynamic_code, w.promotion_id, w.discount_type, w.discount_value,
                           w.min_order_amount, w.source, w.expires_at, w.used_at, w.used_order_id
                   FROM user_vouchers w{hint}
                   WHERE ((@userId IS NOT NULL AND w.user_id = @userId)
                       OR (@userId IS NULL AND w.user_id IS NULL AND w.guest_key = @guestKey))
                     AND ((w.promotion_id IS NULL AND UPPER(w.dynamic_code) = @code)
                       OR w.promotion_id IN (SELECT id FROM promotions WHERE UPPER(code) = @code))
                   ORDER BY CASE WHEN w.used_at IS NULL AND w.used_order_id IS NULL AND
                                     (w.promotion_id IS NOT NULL OR w.expires_at > @nowUtc) THEN 0 ELSE 1 END,
                            CASE WHEN w.promotion_id IS NULL THEN 1 ELSE 0 END, w.id DESC",
                OwnerIdParameter(userId), GuestKeyParameter(guestKey),
                new SqlParameter("@code", code), new SqlParameter("@nowUtc", nowUtc)).FirstOrDefault();
        }

        // ------------------------------------------------------------------ Payment Provider Availability

        /// <summary>
        /// Chỉ hỗ trợ phương thức COD (không phân biệt hoa thường); các phương thức trực tuyến hiện chưa có nhà cung cấp.
        /// </summary>
        public static bool IsPaymentMethodAvailable(QuanLyMuaBanTraSuaEntities db, string paymentMethod)
        {
            if (string.IsNullOrWhiteSpace(paymentMethod)) return false;
            return string.Equals(paymentMethod.Trim(), "COD", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ helpers

        public static string NormalizeVoucherCode(string code)
        {
            return (code ?? string.Empty).Trim().ToUpperInvariant();
        }

        private static DynamicOfferDto MapOfferDto(DynamicOfferRow row, DateTime nowUtc)
        {
            DateTime expiresUtc = AsUtc(row.expires_at);
            int secs = Math.Max(0, (int)Math.Ceiling((expiresUtc - nowUtc).TotalSeconds));
            return new DynamicOfferDto
            {
                IsAvailable = true,
                Code = row.code,
                DiscountType = row.discount_type,
                DiscountValue = row.discount_value,
                MinOrderAmount = row.min_order_amount,
                TierLabel = row.tier_label,
                Id = row.id,
                ExpiresAt = expiresUtc,
                SecondsRemaining = secs
            };
        }

        public static decimal CalculateDiscount(string discountType, decimal discountValue, decimal subtotal)
        {
            decimal safeSubtotal = Math.Max(0m, subtotal);
            if (string.Equals(discountType, "percent", StringComparison.OrdinalIgnoreCase))
                return Math.Min(Math.Round(safeSubtotal * discountValue / 100m, 0, MidpointRounding.AwayFromZero), safeSubtotal);
            return Math.Min(Math.Max(0m, discountValue), safeSubtotal);
        }
    }

    // ------------------------------------------------------------------ DTOs

    public class DynamicOfferDto
    {
        public int Id { get; set; }
        public bool IsAvailable { get; set; }
        public string Message { get; set; }
        public string Code { get; set; }
        public string DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public decimal MinOrderAmount { get; set; }
        public string TierLabel { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int SecondsRemaining { get; set; }

        public bool IsPercent => string.Equals(DiscountType, "percent", StringComparison.OrdinalIgnoreCase);
        public string DisplayValue => !IsAvailable
            ? string.Empty
            : (IsPercent
                ? DiscountValue.ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + "%"
                : DiscountValue.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫");
        public string BadgeClass => TierLabel != null && TierLabel.StartsWith("silver", StringComparison.OrdinalIgnoreCase)
            ? "voucher-silver"
            : "voucher-bronze";

        public static DynamicOfferDto Unavailable(string message) => new DynamicOfferDto
        {
            IsAvailable = false,
            Message = message
        };
    }

    public class SaveOfferResult
    {
        public bool Success { get; set; }
        public bool IsUnavailable { get; set; }
        public bool AlreadySaved { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string Message { get; set; }
        public string VoucherCode { get; set; }

        public static SaveOfferResult Fail(string msg) => new SaveOfferResult { Success = false, Message = msg };
        public static SaveOfferResult Unavailable(string msg) => new SaveOfferResult { Success = false, IsUnavailable = true, Message = msg };
    }

    public class WalletVoucherDto
    {
        public int Id { get; set; }
        public int? PromotionId { get; set; }
        public int? DynamicOfferId { get; set; }
        public string Code { get; set; }
        public string DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public decimal MinOrderAmount { get; set; }
        public decimal? MaxDiscountAmount { get; set; }
        public DateTime? PromotionEndDate { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string Source { get; set; }

        public string SourceLabel => PromotionId.HasValue ? "Mã cửa hàng" : Source == "wheel" ? "Thưởng vòng quay" : "Voucher tự sinh";
        public bool IsShipping => PromotionService.IsShippingDiscountType(DiscountType);
        public string DiscountLabel => IsShipping ? "Giảm phí vận chuyển" : "Giảm " + DisplayValue;
        public bool IsPercent => string.Equals(DiscountType, "percent", StringComparison.OrdinalIgnoreCase);
        public string DisplayValue => IsPercent
            ? DiscountValue.ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + "%"
            : DiscountValue.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";
        public string BadgeClass => string.Equals(Source, "wheel", StringComparison.OrdinalIgnoreCase)
            ? "voucher-gold"
            : (IsPercent ? "voucher-silver" : "voucher-bronze");
    }

    public class WalletPreviewResult
    {
        public bool Success { get; set; }
        public bool IsUnavailable { get; set; }
        public int WalletVoucherId { get; set; }
        public string Code { get; set; }
        public string DiscountType { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TotalAfterDiscount { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string Message { get; set; }

        public static WalletPreviewResult Fail(string msg) => new WalletPreviewResult { Success = false, Message = msg };
        public static WalletPreviewResult Unavailable(string msg) => new WalletPreviewResult { Success = false, IsUnavailable = true, Message = msg };
    }

    public class UnifiedVoucherResult
    {
        public bool IsShippingDiscount => DiscountType == "ship";
        public string VoucherType => IsShippingDiscount ? "SHIP" : "ITEM";

        public bool IsValid { get; set; }
        public bool IsWalletVoucher { get; set; }
        public int? WalletVoucherId { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int? PromotionId { get; set; }
        public string Code { get; set; }
        public string DiscountType { get; set; }
        public decimal Subtotal { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TotalAfterDiscount { get; set; }
        public string Message { get; set; }

        public static UnifiedVoucherResult Invalid(decimal subtotal, string message) => new UnifiedVoucherResult
        {
            IsValid = false,
            Subtotal = subtotal,
            DiscountAmount = 0m,
            TotalAfterDiscount = subtotal,
            Message = message
        };
    }

    internal class UserVoucherRow
    {
        public int id { get; set; }
        public string dynamic_code { get; set; }
        public int? promotion_id { get; set; }
        public string discount_type { get; set; }
        public decimal discount_value { get; set; }
        public decimal min_order_amount { get; set; }
        public string source { get; set; }
        public DateTime expires_at { get; set; }
        public DateTime? used_at { get; set; }
        public int? used_order_id { get; set; }
    }

    internal class GuestVoucherMergeRow
    {
        public int id { get; set; }
        public int? promotion_id { get; set; }
        public int? dynamic_offer_id { get; set; }
        public string dynamic_code { get; set; }
        public DateTime? used_at { get; set; }
        public DateTime expires_at { get; set; }
    }

    internal class DynamicOfferRow
    {
        public int id { get; set; }
        public string code { get; set; }
        public string discount_type { get; set; }
        public decimal discount_value { get; set; }
        public decimal min_order_amount { get; set; }
        public string tier_label { get; set; }
        public DateTime expires_at { get; set; }
    }
}
