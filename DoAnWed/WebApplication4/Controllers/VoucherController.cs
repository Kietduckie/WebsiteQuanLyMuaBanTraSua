using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Web.UI;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class VoucherController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db =
            new QuanLyMuaBanTraSuaEntities();

        private static readonly CultureInfo Vi =
            CultureInfo.GetCultureInfo("vi-VN");

        // ==================== KIỂM TRA TÀI KHOẢN ====================
        private int? GetCurrentCustomerId()
        {
            int? userId = CartService.GetCurrentUserId(Session);

            if (!userId.HasValue || userId.Value <= 0)
            {
                return null;
            }

            bool isCustomer = db.users.Any(u =>
                u.id == userId.Value &&
                u.status &&
                u.role == "customer");

            return isCustomer ? userId : null;
        }

        // ==================== KIỂM TRA DANH SÁCH NULL ====================
        private static IEnumerable<T> EmptyIfNull<T>(
            IEnumerable<T> source)
        {
            return source ?? Enumerable.Empty<T>();
        }

        // ==================== LẤY VOUCHER CỬA HÀNG ====================
        private List<promotions> GetStorePromotions()
        {
            DateTime today = DateTime.UtcNow.AddHours(7).Date;

            // Hiển thị voucher đã bắt đầu, còn hạn
            // và được Admin bật trạng thái
            // Không loại bỏ voucher hết lượt sử dụng
            return db.promotions
                .AsNoTracking()
                .Where(p =>
                    p.status &&
                    p.start_date <= today &&
                    p.end_date >= today)
                .OrderBy(p =>
                    p.usage_limit.HasValue &&
                    p.used_count >= p.usage_limit.Value)
                .ThenBy(p => p.end_date)
                .ThenByDescending(p => p.id)
                .ToList();
        }

        // ==================== TRANG KHO VOUCHER ====================
        [HttpGet]
        [OutputCache(Duration = 0,
            NoStore = true,
            Location = OutputCacheLocation.None)]
        public ActionResult Index(string tab)
        {
            bool showSaved = string.Equals(
                tab,
                "da-luu",
                StringComparison.OrdinalIgnoreCase);

            int? userId = GetCurrentCustomerId();
            DateTime nowUtc = DateTime.UtcNow;

            // Luôn lấy voucher cửa hàng ở cả hai tab
            var promotions = GetStorePromotions();

            // Lấy ví voucher của khách hàng
            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            // Không cho phép danh sách null
            var savedVouchers = EmptyIfNull(wallet)
                .Where(v => v.ExpiresAt > nowUtc)
                .Where(v =>
                    !v.PromotionId.HasValue ||
                    promotions.Any(p =>
                        p.id == v.PromotionId.Value))
                .OrderBy(v => v.ExpiresAt)
                .ToList();

            // Lấy voucher tự sinh hiện tại
            var currentOffer =
                VoucherService.GetOrCreateCurrentOffer(db);

            // Truyền đầy đủ dữ liệu cho cả hai tab
            var model = new VoucherPageViewModel
            {
                ShowSaved = showSaved,
                WalletUnavailable = unavailable,
                CurrentOffer = currentOffer,
                Promotions = promotions,
                SavedVouchers = savedVouchers
            };

            return View(model);
        }

        // ==================== VOUCHER ĐÃ LƯU TẠI GIỎ HÀNG ====================
        [HttpGet]
        [OutputCache(Duration = 0,
            NoStore = true,
            Location = OutputCacheLocation.None)]
        public PartialViewResult WalletOptions()
        {
            int? userId = GetCurrentCustomerId();

            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            var promotions = GetStorePromotions();
            DateTime nowUtc = DateTime.UtcNow;

            // Chỉ lấy voucher còn hạn và còn lượt
            // để sử dụng tại giỏ hàng, thanh toán
            var availableWallet = EmptyIfNull(wallet)
                .Where(v => v.ExpiresAt > nowUtc)
                .Where(v =>
                    !v.PromotionId.HasValue ||
                    promotions.Any(p =>
                        p.id == v.PromotionId.Value &&
                        (!p.usage_limit.HasValue ||
                         p.used_count < p.usage_limit.Value)))
                .OrderBy(v => v.ExpiresAt)
                .ToList();

            ViewBag.WalletUnavailable = unavailable;

            return PartialView(
                "~/Views/Shared/_WalletVoucherOptions.cshtml",
                availableWallet);
        }

        // ==================== LƯU VOUCHER ====================
        // ==================== LƯU VOUCHER ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Save(string code, int? offerId, int? promotionId)
        {
            // Kiểm tra tài khoản đăng nhập
            int? userId = CartService.GetCurrentUserId(Session);

            if (!userId.HasValue || userId.Value <= 0)
            {
                TempData["VoucherError"] =
                    "Vui lòng đăng nhập để lưu voucher.";

                return RedirectToAction("DangNhap", "NguoiDung",
                    new
                    {
                        returnUrl = Url.Action("Index", "Voucher")
                    });
            }

            // Kiểm tra tài khoản khách hàng đang hoạt động
            var user = db.users.FirstOrDefault(u =>
                u.id == userId.Value &&
                u.status &&
                u.role == "customer");

            if (user == null)
            {
                TempData["VoucherError"] =
                    "Vui lòng sử dụng tài khoản khách hàng để lưu voucher.";

                return RedirectToAction("Index");
            }

            // Kiểm tra thông tin gửi lên
            if (!ModelState.IsValid)
            {
                TempData["VoucherError"] =
                    "Thông tin voucher không hợp lệ.";

                return RedirectToAction("Index");
            }

            // ==================== LƯU VOUCHER CỬA HÀNG ====================
            if (promotionId.HasValue)
            {
                DateTime today = DateTime.UtcNow.AddHours(7).Date;

                var promotion = db.promotions.FirstOrDefault(p =>
                    p.id == promotionId.Value);

                if (promotion == null)
                {
                    TempData["VoucherError"] =
                        "Voucher không tồn tại.";

                    return RedirectToAction("Index");
                }

                // Kiểm tra thời hạn và trạng thái
                if (!promotion.status ||
                    promotion.start_date.Date > today ||
                    promotion.end_date.Date < today)
                {
                    TempData["VoucherError"] =
                        "Voucher không còn hiệu lực.";

                    return RedirectToAction("Index");
                }

                // Kiểm tra lượt sử dụng
                if (promotion.usage_limit.HasValue &&
                    promotion.used_count >= promotion.usage_limit.Value)
                {
                    TempData["VoucherError"] =
                        "Voucher đã hết lượt sử dụng.";

                    return RedirectToAction("Index");
                }

                // Lưu voucher theo tài khoản, không lưu cho khách vãng lai
                var result = VoucherService.SavePromotion(
                    db,
                    userId,
                    null,
                    promotionId.Value);

                TempData[result.Success
                    ? "VoucherSuccess"
                    : "VoucherError"] = result.Message;

                // Giữ nguyên tab Tất cả voucher
                return RedirectToAction("Index", "Voucher");
            }

            // ==================== LƯU VOUCHER TỰ SINH ====================
            if (string.IsNullOrWhiteSpace(code))
            {
                TempData["VoucherError"] =
                    "Mã voucher không hợp lệ.";

                return RedirectToAction("Index");
            }

            var offerResult = VoucherService.SaveOffer(
                db,
                userId,
                null,
                code,
                offerId);

            TempData[offerResult.Success
                ? "VoucherSuccess"
                : "VoucherError"] = offerResult.Message;

            // Không chuyển sang tab Voucher đã lưu
            return RedirectToAction("Index", "Voucher");
        }

        // ==================== API LẤY VOUCHER TỰ SINH ====================
        [HttpGet]
        [OutputCache(Duration = 0,
            NoStore = true,
            Location = OutputCacheLocation.None)]
        public JsonResult GetCurrentOffer()
        {
            var offer =
                VoucherService.GetOrCreateCurrentOffer(db);

            if (offer == null || !offer.IsAvailable)
            {
                return Json(new
                {
                    available = false,
                    isFallback = false,
                    code = (string)null,
                    message = offer != null
                        ? offer.Message
                        : "Ưu đãi hiện chưa khả dụng."
                }, JsonRequestBehavior.AllowGet);
            }

            int? userId = GetCurrentCustomerId();

            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            bool alreadySaved = EmptyIfNull(wallet)
                .Any(v =>
                    v.DynamicOfferId == offer.Id ||
                    (v.Source == "dynamic" &&
                     v.Code == offer.Code));

            return Json(new
            {
                available = true,
                id = offer.Id,
                code = offer.Code,
                discountType = offer.DiscountType,
                discountValue = offer.DiscountValue,
                displayValue = offer.DisplayValue,
                minOrderAmount = offer.MinOrderAmount,
                tierLabel = offer.TierLabel,
                badgeClass = offer.BadgeClass,
                isPercent = offer.IsPercent,
                expiresAt = DateTime.SpecifyKind(
                    offer.ExpiresAt,
                    DateTimeKind.Utc).ToString("o"),
                secondsRemaining = offer.SecondsRemaining,
                isSaved = alreadySaved,
                walletUnavailable = unavailable,
                isFallback = false
            }, JsonRequestBehavior.AllowGet);
        }

        // ==================== API VOUCHER CỬA HÀNG ====================
        [HttpGet]
        [OutputCache(Duration = 0,
            NoStore = true,
            Location = OutputCacheLocation.None)]
        public JsonResult GetStorePromotionsJson()
        {
            int? userId = GetCurrentCustomerId();

            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            var savedIds = new HashSet<int>(
                EmptyIfNull(wallet)
                    .Where(v =>
                        v.PromotionId.HasValue &&
                        v.ExpiresAt > DateTime.UtcNow)
                    .Select(v => v.PromotionId.Value));

            var promotions = GetStorePromotions()
                .Select(p => new
                {
                    id = p.id,
                    code = p.code,
                    description = p.description,
                    discountType = p.discount_type,
                    discountValue = p.discount_value,
                    minOrderAmount = p.min_order_amount,
                    maxDiscountAmount = p.max_discount_amount,

                    startDate = p.start_date.ToString(
                        "dd/MM/yyyy", Vi),

                    endDate = p.end_date.ToString(
                        "dd/MM/yyyy", Vi),

                    usageLimit = p.usage_limit,
                    usedCount = p.used_count,

                    remainingUses = p.usage_limit.HasValue
                        ? (int?)Math.Max(
                            0,
                            p.usage_limit.Value - p.used_count)
                        : null,

                    isOutOfStock =
                        p.usage_limit.HasValue &&
                        p.used_count >= p.usage_limit.Value,

                    isSaved = savedIds.Contains(p.id),
                    source = "promotion"
                })
                .ToList();

            return Json(new
            {
                success = true,
                walletUnavailable = unavailable,
                vouchers = promotions
            }, JsonRequestBehavior.AllowGet);
        }

        // ==================== API LƯU VOUCHER TỰ SINH ====================
        // ==================== API LƯU VOUCHER ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult SaveOffer(string code)
        {
            int? userId = CartService.GetCurrentUserId(Session);

            if (!userId.HasValue || userId.Value <= 0)
            {
                return Json(new
                {
                    success = false,
                    requireLogin = true,
                    message = "Vui lòng đăng nhập để lưu voucher.",
                    redirectUrl = Url.Action("DangNhap", "NguoiDung")
                });
            }

            bool isCustomer = db.users.Any(u =>
                u.id == userId.Value &&
                u.status &&
                u.role == "customer");

            if (!isCustomer)
            {
                return Json(new
                {
                    success = false,
                    requireLogin = false,
                    message = "Chỉ tài khoản khách hàng được lưu voucher."
                });
            }

            var result = VoucherService.SaveOffer(
                db, userId, null, code);

            if (!result.Success)
            {
                return Json(new
                {
                    success = false,
                    unavailable = result.IsUnavailable,
                    alreadySaved = result.AlreadySaved,
                    message = result.Message
                });
            }

            DateTime expiresUtc = DateTime.SpecifyKind(
                result.ExpiresAt,
                DateTimeKind.Utc);

            int minsRemaining = Math.Max(
                0,
                (int)Math.Ceiling(
                    (expiresUtc - DateTime.UtcNow).TotalMinutes));

            return Json(new
            {
                success = true,
                alreadySaved = result.AlreadySaved,
                isGuest = false,
                message = result.Message,
                voucherCode = result.VoucherCode,
                expiresAt = expiresUtc.ToString("o"),
                expiresIn = $"{minsRemaining} phút"
            });
        }

        // ==================== API VOUCHER ĐÃ LƯU ====================
        [HttpGet]
        [OutputCache(Duration = 0,
            NoStore = true,
            Location = OutputCacheLocation.None)]
        public JsonResult GetWallet()
        {
            int? userId = GetCurrentCustomerId();

            if (!userId.HasValue)
            {
                return Json(new
                {
                    success = false,
                    isGuest = true,
                    message = "Vui lòng đăng nhập để xem voucher.",
                    vouchers = new object[0]
                }, JsonRequestBehavior.AllowGet);
            }

            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            if (unavailable)
            {
                return Json(new
                {
                    success = false,
                    unavailable = true,
                    message = "Tính năng ví voucher hiện chưa khả dụng.",
                    vouchers = new object[0]
                }, JsonRequestBehavior.AllowGet);
            }

            var promotions = GetStorePromotions();
            DateTime nowUtc = DateTime.UtcNow;

            var vouchers = EmptyIfNull(wallet)
                .Where(v => v.ExpiresAt > nowUtc)
                .Where(v =>
                    !v.PromotionId.HasValue ||
                    promotions.Any(p =>
                        p.id == v.PromotionId.Value))
                .Select(v =>
                {
                    var promotion = v.PromotionId.HasValue
                        ? promotions.FirstOrDefault(p =>
                            p.id == v.PromotionId.Value)
                        : null;

                    bool isOutOfStock =
                        promotion != null &&
                        promotion.usage_limit.HasValue &&
                        promotion.used_count >=
                            promotion.usage_limit.Value;

                    return new
                    {
                        id = v.Id,
                        code = v.Code,
                        promotionId = v.PromotionId,
                        dynamicOfferId = v.DynamicOfferId,
                        discountType = v.DiscountType,
                        discountValue = v.DiscountValue,
                        displayValue = v.DisplayValue,
                        minOrderAmount = v.MinOrderAmount,
                        maxDiscountAmount = v.MaxDiscountAmount,

                        expiresAt = DateTime.SpecifyKind(
                            v.ExpiresAt,
                            DateTimeKind.Utc).ToString("o"),

                        source = v.Source,
                        sourceLabel = v.SourceLabel,
                        discountLabel = v.DiscountLabel,
                        badgeClass = v.BadgeClass,

                        isSaved = true,
                        isOutOfStock = isOutOfStock,

                        remainingUses =
                            promotion != null &&
                            promotion.usage_limit.HasValue
                                ? (int?)Math.Max(
                                    0,
                                    promotion.usage_limit.Value -
                                    promotion.used_count)
                                : null
                    };
                })
                .ToArray();

            return Json(new
            {
                success = true,
                isGuest = false,
                vouchers
            }, JsonRequestBehavior.AllowGet);
        }

        // ==================== KIỂM TRA MỨC GIẢM ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult PreviewWalletVoucher(
            string code,
            decimal subtotal)
        {
            int? userId = GetCurrentCustomerId();

            if (!userId.HasValue)
            {
                return Json(new
                {
                    success = false,
                    message = "Vui lòng đăng nhập để sử dụng voucher."
                });
            }

            if (!ModelState.IsValid ||
                subtotal <= 0 ||
                string.IsNullOrWhiteSpace(code))
            {
                return Json(new
                {
                    success = false,
                    message = "Thông tin áp dụng voucher không hợp lệ."
                });
            }

            code = VoucherService.NormalizeVoucherCode(code);

            var wallet = VoucherService.GetWallet(
                db,
                userId,
                null,
                out bool unavailable);

            if (unavailable)
            {
                return Json(new
                {
                    success = false,
                    unavailable = true,
                    message = "Ví voucher hiện chưa khả dụng."
                });
            }

            var savedVoucher = EmptyIfNull(wallet)
                .FirstOrDefault(v =>
                    string.Equals(
                        v.Code,
                        code,
                        StringComparison.OrdinalIgnoreCase));

            if (savedVoucher == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Voucher chưa được lưu hoặc đã hết hạn."
                });
            }

            // Kiểm tra lại trạng thái voucher Admin
            if (savedVoucher.PromotionId.HasValue)
            {
                DateTime today =
                    DateTime.UtcNow.AddHours(7).Date;

                var promotion = db.promotions
                    .AsNoTracking()
                    .FirstOrDefault(p =>
                        p.id == savedVoucher.PromotionId.Value);

                if (promotion == null ||
                    !promotion.status ||
                    promotion.start_date.Date > today ||
                    promotion.end_date.Date < today)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Voucher không còn hiệu lực."
                    });
                }

                if (promotion.usage_limit.HasValue &&
                    promotion.used_count >=
                    promotion.usage_limit.Value)
                {
                    return Json(new
                    {
                        success = false,
                        message = "Voucher đã hết lượt sử dụng."
                    });
                }

                // Dùng PromotionService để tính đúng mức giảm
                // và mức giảm tối đa do Admin thiết lập
                var promotionPreview =
                    PromotionService.PreviewPromotion(
                        db,
                        code,
                        subtotal);

                if (!promotionPreview.IsValid)
                {
                    return Json(new
                    {
                        success = false,
                        message = promotionPreview.Message
                    });
                }

                return Json(new
                {
                    success = true,
                    code = promotionPreview.Code,
                    discountAmount =
                        promotionPreview.DiscountAmount,
                    totalAfterDiscount =
                        promotionPreview.TotalAfterDiscount,
                    expiresAt = DateTime.SpecifyKind(
                        savedVoucher.ExpiresAt,
                        DateTimeKind.Utc).ToString("o"),
                    message = promotionPreview.Message
                });
            }

            // Kiểm tra voucher tự sinh
            var preview = VoucherService.PreviewWalletVoucher(
                db,
                userId,
                null,
                code,
                subtotal);

            if (!preview.Success)
            {
                return Json(new
                {
                    success = false,
                    unavailable = preview.IsUnavailable,
                    message = preview.Message
                });
            }

            return Json(new
            {
                success = true,
                code = preview.Code,
                discountAmount = preview.DiscountAmount,
                totalAfterDiscount = preview.TotalAfterDiscount,
                expiresAt = DateTime.SpecifyKind(
                    preview.ExpiresAt,
                    DateTimeKind.Utc).ToString("o"),
                message = preview.Message
            });
        }

        // ==================== KIỂM TRA VÒNG QUAY THƯỞNG ====================
        // Giữ API cũ để tương thích với các trang hiện tại
        [HttpGet]
        public JsonResult CheckWheelEligibility(int orderId)
        {
            int? userId = GetCurrentCustomerId();

            if (!userId.HasValue)
            {
                return Json(new
                {
                    available = true,
                    eligible = false,
                    reason = "Chưa đăng nhập."
                }, JsonRequestBehavior.AllowGet);
            }

            var result = RewardWheelService.CheckEligibility(
                db,
                orderId,
                userId.Value);

            return Json(new
            {
                available = result.IsAvailable,
                eligible = result.Eligible,
                alreadySpun = result.AlreadySpun,
                spinGranted = result.SpinGranted,
                resultPct = result.SpinResultPct,
                voucherCode = result.VoucherCode,

                expiresAt = result.ExpiresAt.HasValue
                    ? DateTime.SpecifyKind(
                        result.ExpiresAt.Value,
                        DateTimeKind.Utc).ToString("o")
                    : null,

                reason = result.Reason
            }, JsonRequestBehavior.AllowGet);
        }

        // ==================== API QUAY THƯỞNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Spin(int orderId)
        {
            int? userId = GetCurrentCustomerId();

            if (!userId.HasValue)
            {
                return Json(new
                {
                    success = false,
                    message = "Vui lòng đăng nhập."
                });
            }

            var result = RewardWheelService.Spin(
                db,
                orderId,
                userId.Value);

            return Json(new
            {
                success = result.Success,
                unavailable = result.IsUnavailable,
                alreadySpun = result.AlreadySpun,
                resultPct = result.ResultPct,
                voucherCode = result.VoucherCode,
                validDays = result.ValidDays,

                expiresAt = result.ExpiresAt.HasValue
                    ? DateTime.SpecifyKind(
                        result.ExpiresAt.Value,
                        DateTimeKind.Utc).ToString("o")
                    : null,

                message = result.Message
            });
        }

        // ==================== TÌM KIẾM SẢN PHẨM ====================
        [HttpGet]
        public JsonResult SearchProducts(string q)
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Json(new
                {
                    results = new object[0]
                }, JsonRequestBehavior.AllowGet);
            }

            q = q.Trim();

            string normalized =
                NormalizeVietnamese(q.ToLowerInvariant());

            try
            {
                var products = db.products
                    .AsNoTracking()
                    .Where(p =>
                        p.status &&
                        p.categories != null &&
                        p.categories.status)
                    .ToList()
                    .Where(p =>
                        NormalizeVietnamese(
                            (p.name ?? "").ToLowerInvariant()
                        ).Contains(normalized) ||

                        NormalizeVietnamese(
                            (p.description ?? "").ToLowerInvariant()
                        ).Contains(normalized))
                    .OrderByDescending(p => p.is_featured)
                    .ThenBy(p => p.name)
                    .Take(5)
                    .Select(p => new
                    {
                        id = p.id,
                        name = p.name,
                        price = p.price.ToString("N0", Vi) + " ₫",
                        url = Url.Action(
                            "Details",
                            "SanPham",
                            new { id = p.id })
                    })
                    .ToList();

                return Json(new
                {
                    results = products
                }, JsonRequestBehavior.AllowGet);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    ex.ToString());

                return Json(new
                {
                    results = new object[0]
                }, JsonRequestBehavior.AllowGet);
            }
        }

        // ==================== CHUẨN HÓA TIẾNG VIỆT ====================
        private static string NormalizeVietnamese(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            var normalized = s.Normalize(
                System.Text.NormalizationForm.FormD);

            var builder = new System.Text.StringBuilder();

            foreach (char c in normalized)
            {
                var category =
                    CharUnicodeInfo.GetUnicodeCategory(c);

                if (category != UnicodeCategory.NonSpacingMark)
                {
                    builder.Append(c);
                }
            }

            return builder.ToString()
                .Normalize(
                    System.Text.NormalizationForm.FormC)
                .Replace('đ', 'd')
                .Replace('Đ', 'D');
        }

        // ==================== GIẢI PHÓNG DATABASE ====================
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                db.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}