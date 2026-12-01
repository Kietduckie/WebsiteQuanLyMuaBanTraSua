using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    /// <summary>
    /// Dịch vụ vòng quay thưởng (Reward Wheel).
    ///
    /// Điều kiện đủ điều kiện:
    ///   - Chỉ chính người mua đơn hàng (order.user_id == userId, không cho đơn người khác).
    ///   - Đơn hàng không bị hủy ('cancelled' / 'canceled').
    ///   - Tổng hóa đơn >= 120.000đ.
    ///   - Đơn COD đã được chấp nhận (status thuộc processing / completed / confirmed / accepted, hoặc đã paid)
    ///     HOẶC đơn thanh toán online đã xác nhận thanh toán (payment_status == 'paid').
    ///   - Một kết quả / lượt quay duy nhất cho mỗi đơn hàng.
    ///
    /// Kết quả rút thăm (server-side, RNG không thiên lệch):
    ///   50% -> giảm 8%
    ///   40% -> giảm 10%
    ///    9% -> giảm 12%
    ///    1% -> giảm 50%
    ///
    /// Voucher thưởng lưu nguyên tử vào ví của chủ đơn hàng, hiệu lực đúng 7 ngày UTC từ lúc quay,
    /// chỉ dùng được ở lần mua sau. Các lần gọi lại đồng thời trả về nguyên mã, % giảm và hạn dùng gốc.
    /// </summary>
    public static class RewardWheelService
    {
        private const decimal MIN_ORDER_TOTAL = 120000m;
        private const int WHEEL_VALID_DAYS = 7;
        private const string WHEEL_VOUCHER_PREFIX = "WHEEL_";

        private static readonly int[] SpinResults = { 8, 10, 12, 50 };
        private static readonly int[] CumulWeights = { 50, 90, 99, 100 };

        private static readonly HashSet<string> AcceptedCodStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "processing", "completed", "confirmed", "accepted"
        };

        private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

        // ------------------------------------------------------------------ Eligibility

        public static WheelEligibilityDto CheckEligibility(QuanLyMuaBanTraSuaEntities db, int orderId, int userId)
        {
            if (db == null || !HasWheelSchema(db))
            {
                return WheelEligibilityDto.Unavailable("Tính năng vòng quay thưởng hiện chưa khả dụng.");
            }

            try
            {
                var order = db.orders.Find(orderId);
                if (!ValidateOrderQualification(order, userId, out string failReason))
                {
                    return new WheelEligibilityDto
                    {
                        IsAvailable = true,
                        Eligible = false,
                        Reason = failReason
                    };
                }

                var spinRow = LoadExistingSpinWithVoucher(db, orderId);
                bool alreadySpun = spinRow != null && spinRow.spun_at.HasValue;

                return new WheelEligibilityDto
                {
                    IsAvailable = true,
                    Eligible = !alreadySpun,
                    AlreadySpun = alreadySpun,
                    SpinGranted = spinRow != null,
                    SpinId = spinRow?.id,
                    SpinResultPct = alreadySpun ? spinRow.spin_result_pct : 0,
                    VoucherCode = alreadySpun ? spinRow.voucher_code : null,
                    ExpiresAt = alreadySpun && spinRow.voucher_expires_at.HasValue
                        ? VoucherService.AsUtc(spinRow.voucher_expires_at.Value)
                        : (DateTime?)null,
                    Reason = alreadySpun ? "Bạn đã quay thưởng cho đơn hàng này." : null
                };
            }
            catch (Exception ex)
            {
                if (VoucherService.IsSchemaMissingException(ex))
                {
                    return WheelEligibilityDto.Unavailable("Tính năng vòng quay thưởng hiện chưa khả dụng.");
                }
                return new WheelEligibilityDto
                {
                    IsAvailable = true,
                    Eligible = false,
                    Reason = "Không thể kiểm tra điều kiện vòng quay lúc này."
                };
            }
        }

        // ------------------------------------------------------------------ Spin

        public static SpinResult Spin(QuanLyMuaBanTraSuaEntities db, int orderId, int userId)
        {
            if (db == null || !HasWheelSchema(db))
            {
                return SpinResult.Unavailable("Tính năng vòng quay thưởng hiện chưa khả dụng.");
            }

            try
            {
                var order = db.orders.Find(orderId);
                if (!ValidateOrderQualification(order, userId, out string failReason))
                {
                    return SpinResult.Fail(failReason);
                }

                var fastExisting = LoadExistingSpinWithVoucher(db, orderId);
                if (fastExisting != null && fastExisting.spun_at.HasValue)
                {
                    return BuildSpinResult(
                        fastExisting.spin_result_pct,
                        fastExisting.voucher_code,
                        fastExisting.voucher_expires_at,
                        alreadySpun: true);
                }

                using (var txn = db.Database.BeginTransaction())
                {
                    try
                    {
                        VoucherService.AcquireTransactionAppLock(db, $"RewardWheelSpin_{orderId}");

                        // Re-check inside lock for idempotency / concurrent retries
                        var lockedExisting = LoadExistingSpinWithVoucher(db, orderId);
                        if (lockedExisting != null && lockedExisting.spun_at.HasValue)
                        {
                            txn.Commit();
                            return BuildSpinResult(
                                lockedExisting.spin_result_pct,
                                lockedExisting.voucher_code,
                                lockedExisting.voucher_expires_at,
                                alreadySpun: true);
                        }

                        DateTime nowUtc = DateTime.UtcNow;
                        DateTime expiresAtUtc = nowUtc.AddDays(WHEEL_VALID_DAYS);
                        int pct = DrawResult();
                        string voucherCode = GenerateUniqueWheelCode(db, nowUtc);

                        // Insert voucher into owner's wallet first to get identity cleanly via OUTPUT INSERTED.id
                        int newVoucherId = db.Database.SqlQuery<int>(
                            @"INSERT INTO user_vouchers
                                (user_id, guest_key, dynamic_offer_id, dynamic_code, discount_type, discount_value, min_order_amount, source, saved_at, expires_at)
                              OUTPUT INSERTED.id
                              VALUES (@p0, NULL, NULL, @p1, 'percent', @p2, 0, 'wheel', @p3, @p4)",
                            userId, voucherCode, (decimal)pct, nowUtc, expiresAtUtc).First();

                        if (lockedExisting == null)
                        {
                            db.Database.ExecuteSqlCommand(
                                @"INSERT INTO reward_wheel_spins (order_id, user_id, spin_result_pct, user_voucher_id, spun_at, created_at)
                                  VALUES (@p0, @p1, @p2, @p3, @p4, @p5)",
                                orderId, userId, pct, newVoucherId, nowUtc, nowUtc);
                        }
                        else
                        {
                            int updated = db.Database.ExecuteSqlCommand(
                                @"UPDATE reward_wheel_spins
                                  SET spin_result_pct = @p0, user_voucher_id = @p1, spun_at = @p2
                                  WHERE order_id = @p3 AND spun_at IS NULL",
                                pct, newVoucherId, nowUtc, orderId);

                            if (updated == 0)
                            {
                                txn.Rollback();
                                var winner = LoadExistingSpinWithVoucher(db, orderId);
                                if (winner != null && winner.spun_at.HasValue)
                                {
                                    return BuildSpinResult(
                                        winner.spin_result_pct,
                                        winner.voucher_code,
                                        winner.voucher_expires_at,
                                        alreadySpun: true);
                                }
                                return SpinResult.Fail("Không thể hoàn tất quay thưởng lúc này.");
                            }
                        }

                        txn.Commit();
                        return BuildSpinResult(pct, voucherCode, expiresAtUtc, alreadySpun: false);
                    }
                    catch (Exception ex) when (IsUniqueConstraintViolation(ex))
                    {
                        txn.Rollback();
                        var winner = LoadExistingSpinWithVoucher(db, orderId);
                        if (winner != null && winner.spun_at.HasValue)
                        {
                            return BuildSpinResult(
                                winner.spin_result_pct,
                                winner.voucher_code,
                                winner.voucher_expires_at,
                                alreadySpun: true);
                        }
                        return SpinResult.Fail("Lượt quay cho đơn hàng này đã được ghi nhận.");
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
                if (VoucherService.IsSchemaMissingException(ex))
                {
                    return SpinResult.Unavailable("Tính năng vòng quay thưởng hiện chưa khả dụng.");
                }
                return SpinResult.Fail("Không thể thực hiện quay thưởng lúc này. Vui lòng thử lại sau.");
            }
        }

        // ------------------------------------------------------------------ Helpers

        private static bool HasWheelSchema(QuanLyMuaBanTraSuaEntities db)
        {
            if (db == null) return false;
            try
            {
                int ok = db.Database.SqlQuery<int>(
                    @"SELECT CASE
                        WHEN OBJECT_ID('dbo.reward_wheel_spins', 'U') IS NOT NULL
                         AND OBJECT_ID('dbo.user_vouchers', 'U') IS NOT NULL
                         AND COL_LENGTH('dbo.user_vouchers', 'guest_key') IS NOT NULL
                        THEN 1 ELSE 0 END").FirstOrDefault();
                return ok == 1;
            }
            catch
            {
                return false;
            }
        }

        private static bool ValidateOrderQualification(orders order, int userId, out string reason)
        {
            reason = null;

            if (order == null || order.user_id != userId)
            {
                reason = "Đơn hàng không tồn tại hoặc không thuộc tài khoản của bạn.";
                return false;
            }

            string status = (order.status ?? string.Empty).Trim();
            if (string.Equals(status, "cancelled", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, "canceled", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Đơn hàng đã bị hủy.";
                return false;
            }

            if (order.total < MIN_ORDER_TOTAL)
            {
                reason = $"Đơn hàng cần tổng thanh toán tối thiểu {MIN_ORDER_TOTAL.ToString("N0", Vi)} ₫ để nhận vòng quay thưởng.";
                return false;
            }

            string paymentMethod = (order.payment_method ?? string.Empty).Trim();
            string paymentStatus = (order.payment_status ?? string.Empty).Trim();
            bool isPaid = string.Equals(paymentStatus, "paid", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(paymentMethod, "COD", StringComparison.OrdinalIgnoreCase))
            {
                if (!AcceptedCodStatuses.Contains(status) && !isPaid)
                {
                    reason = "Đơn hàng COD cần được cửa hàng xác nhận trước khi tham gia vòng quay thưởng.";
                    return false;
                }
                return true;
            }

            // Online payment orders (BANK_QR, CARD, etc.) must be confirmed paid
            if (!isPaid)
            {
                reason = "Đơn hàng thanh toán trực tuyến chỉ đủ điều kiện quay thưởng sau khi đã xác nhận thanh toán.";
                return false;
            }

            return true;
        }

        private static SpinDetailRow LoadExistingSpinWithVoucher(QuanLyMuaBanTraSuaEntities db, int orderId)
        {
            return db.Database.SqlQuery<SpinDetailRow>(
                @"SELECT TOP 1
                         s.id,
                         s.spun_at,
                         s.spin_result_pct,
                         s.user_voucher_id,
                         v.dynamic_code AS voucher_code,
                         v.expires_at AS voucher_expires_at
                  FROM reward_wheel_spins s
                  LEFT JOIN user_vouchers v ON v.id = s.user_voucher_id
                  WHERE s.order_id = @p0",
                orderId).FirstOrDefault();
        }

        private static int DrawResult()
        {
            int roll = VoucherService.NextUnbiasedInt(100);
            for (int i = 0; i < CumulWeights.Length; i++)
            {
                if (roll < CumulWeights[i])
                    return SpinResults[i];
            }
            return SpinResults[SpinResults.Length - 1];
        }

        private static string GenerateUniqueWheelCode(QuanLyMuaBanTraSuaEntities db, DateTime nowUtc)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                string candidate = WHEEL_VOUCHER_PREFIX + VoucherService.GenerateAlphaNumSuffix(6);
                if (!VoucherService.IsCodeInLiveUse(db, candidate, nowUtc))
                {
                    return candidate;
                }
            }
            throw new InvalidOperationException("Unable to allocate unique wheel voucher code.");
        }

        private static SpinResult BuildSpinResult(int pct, string code, DateTime? expiresAt, bool alreadySpun)
        {
            DateTime? utcExpiry = expiresAt.HasValue ? VoucherService.AsUtc(expiresAt.Value) : (DateTime?)null;
            return new SpinResult
            {
                Success = true,
                AlreadySpun = alreadySpun,
                ResultPct = pct,
                VoucherCode = code,
                ValidDays = WHEEL_VALID_DAYS,
                ExpiresAt = utcExpiry,
                Message = alreadySpun
                    ? $"Bạn đã quay thưởng và nhận được giảm {pct}%."
                    : $"Chúc mừng! Bạn nhận được voucher giảm {pct}% (hiệu lực {WHEEL_VALID_DAYS} ngày)."
            };
        }

        private static bool IsUniqueConstraintViolation(Exception ex)
        {
            Exception cur = ex;
            while (cur != null)
            {
                if (cur is SqlException sqlEx && (sqlEx.Number == 2627 || sqlEx.Number == 2601))
                    return true;
                cur = cur.InnerException;
            }
            return false;
        }
    }

    // ------------------------------------------------------------------ DTOs

    public class WheelEligibilityDto
    {
        public bool IsAvailable { get; set; }
        public bool Eligible { get; set; }
        public bool AlreadySpun { get; set; }
        public bool SpinGranted { get; set; }
        public int? SpinId { get; set; }
        public int SpinResultPct { get; set; }
        public string VoucherCode { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public string Reason { get; set; }

        public static WheelEligibilityDto Unavailable(string reason) => new WheelEligibilityDto
        {
            IsAvailable = false,
            Eligible = false,
            Reason = reason
        };
    }

    public class SpinResult
    {
        public bool Success { get; set; }
        public bool IsUnavailable { get; set; }
        public bool AlreadySpun { get; set; }
        public int ResultPct { get; set; }
        public string VoucherCode { get; set; }
        public int ValidDays { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public string Message { get; set; }

        public static SpinResult Fail(string msg) => new SpinResult { Success = false, Message = msg };
        public static SpinResult Unavailable(string msg) => new SpinResult { Success = false, IsUnavailable = true, Message = msg };
    }

    internal class SpinDetailRow
    {
        public int id { get; set; }
        public DateTime? spun_at { get; set; }
        public int spin_result_pct { get; set; }
        public int? user_voucher_id { get; set; }
        public string voucher_code { get; set; }
        public DateTime? voucher_expires_at { get; set; }
    }
}
