using System;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    /// <summary>
    /// Controller xử lý:
    ///   - Lấy offer động hiện tại (GetCurrentOffer)
    ///   - Lưu offer vào ví (SaveOffer)
    ///   - Lấy danh sách ví voucher (GetWallet)
    ///   - Xem trước voucher ví (PreviewWalletVoucher)
    ///   - Vòng quay thưởng (CheckWheelEligibility, Spin)
    ///   - Tìm kiếm sản phẩm debounced (SearchProducts)
    /// </summary>
    public class VoucherController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();
        private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

        // ================================================================
        // DYNAMIC VOUCHER OFFER
        // ================================================================

        /// <summary>
        /// GET /Voucher/GetCurrentOffer
        /// Trả về offer đang hiển thị theo đồng hồ UTC (tạo mới nếu cần).
        /// Trả về available = false nếu DB chưa migrate (không tạo offer giả).
        /// </summary>
        [HttpGet]
        public JsonResult GetCurrentOffer()
        {
            var offer = VoucherService.GetOrCreateCurrentOffer(db);
            if (!offer.IsAvailable)
            {
                return Json(new
                {
                    available = false,
                    isFallback = false,
                    code = (string)null,
                    message = offer.Message
                }, JsonRequestBehavior.AllowGet);
            }

            return Json(new
            {
                available = true,
                code = offer.Code,
                discountType = offer.DiscountType,
                discountValue = offer.DiscountValue,
                displayValue = offer.DisplayValue,
                minOrderAmount = offer.MinOrderAmount,
                tierLabel = offer.TierLabel,
                badgeClass = offer.BadgeClass,
                isPercent = offer.IsPercent,
                expiresAt = VoucherService.AsUtc(offer.ExpiresAt).ToString("o"),
                secondsRemaining = offer.SecondsRemaining,
                isFallback = false
            }, JsonRequestBehavior.AllowGet);
        }

        /// <summary>
        /// POST /Voucher/SaveOffer
        /// Lưu offer vào ví của người dùng đang đăng nhập hoặc khách vãng lai (persisted guest_key).
        /// Idempotent; hiệu lực 10 phút UTC kể từ lần lưu đầu tiên.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult SaveOffer(string code)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            string guestKey = userId.HasValue ? null : VoucherService.GetOrCreateGuestKey(HttpContext);

            var result = VoucherService.SaveOffer(db, userId, guestKey, code);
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

            DateTime expiresUtc = VoucherService.AsUtc(result.ExpiresAt);
            int minsRemaining = Math.Max(0, (int)Math.Ceiling((expiresUtc - DateTime.UtcNow).TotalMinutes));

            return Json(new
            {
                success = true,
                alreadySaved = result.AlreadySaved,
                isGuest = !userId.HasValue,
                message = result.Message,
                voucherCode = result.VoucherCode,
                expiresAt = expiresUtc.ToString("o"),
                expiresIn = $"{minsRemaining} phút"
            });
        }

        /// <summary>
        /// GET /Voucher/GetWallet
        /// Lấy danh sách voucher còn hiệu lực trong ví (của tài khoản hoặc khách vãng lai).
        /// </summary>
        [HttpGet]
        public JsonResult GetWallet()
        {
            int? userId = CartService.GetCurrentUserId(Session);
            string guestKey = userId.HasValue ? null : VoucherService.GetExistingGuestKey(HttpContext);

            var list = VoucherService.GetWallet(db, userId, guestKey, out bool unavailable);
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

            return Json(new
            {
                success = true,
                isGuest = !userId.HasValue,
                vouchers = list.Select(v => new
                {
                    id = v.Id,
                    code = v.Code,
                    discountType = v.DiscountType,
                    discountValue = v.DiscountValue,
                    displayValue = v.DisplayValue,
                    minOrderAmount = v.MinOrderAmount,
                    expiresAt = VoucherService.AsUtc(v.ExpiresAt).ToString("o"),
                    source = v.Source,
                    badgeClass = v.BadgeClass
                }).ToArray()
            }, JsonRequestBehavior.AllowGet);
        }

        /// <summary>
        /// POST /Voucher/PreviewWalletVoucher
        /// Xem trước mức giảm khi áp voucher ví (không tiêu thụ).
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult PreviewWalletVoucher(string code, decimal subtotal)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            string guestKey = userId.HasValue ? null : VoucherService.GetExistingGuestKey(HttpContext);

            var preview = VoucherService.PreviewWalletVoucher(db, userId, guestKey, code, subtotal);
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
                expiresAt = VoucherService.AsUtc(preview.ExpiresAt).ToString("o"),
                message = preview.Message
            });
        }

        // ================================================================
        // REWARD WHEEL
        // ================================================================

        /// <summary>
        /// GET /Voucher/CheckWheelEligibility?orderId=X
        /// Kiểm tra đơn hàng có đủ điều kiện quay thưởng hay chưa.
        /// </summary>
        [HttpGet]
        public JsonResult CheckWheelEligibility(int orderId)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return Json(new { available = true, eligible = false, reason = "Chưa đăng nhập." }, JsonRequestBehavior.AllowGet);
            }

            var result = RewardWheelService.CheckEligibility(db, orderId, userId.Value);
            return Json(new
            {
                available = result.IsAvailable,
                eligible = result.Eligible,
                alreadySpun = result.AlreadySpun,
                spinGranted = result.SpinGranted,
                resultPct = result.SpinResultPct,
                voucherCode = result.VoucherCode,
                expiresAt = result.ExpiresAt.HasValue ? VoucherService.AsUtc(result.ExpiresAt.Value).ToString("o") : null,
                reason = result.Reason
            }, JsonRequestBehavior.AllowGet);
        }

        /// <summary>
        /// POST /Voucher/Spin
        /// Thực hiện quay thưởng (hoặc trả lại kết quả gốc nếu đã quay). Idempotent, chống race condition.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult Spin(int orderId)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return Json(new { success = false, message = "Vui lòng đăng nhập." });
            }

            var result = RewardWheelService.Spin(db, orderId, userId.Value);
            return Json(new
            {
                success = result.Success,
                unavailable = result.IsUnavailable,
                alreadySpun = result.AlreadySpun,
                resultPct = result.ResultPct,
                voucherCode = result.VoucherCode,
                validDays = result.ValidDays,
                expiresAt = result.ExpiresAt.HasValue ? VoucherService.AsUtc(result.ExpiresAt.Value).ToString("o") : null,
                message = result.Message
            });
        }

        // ================================================================
        // PRODUCT SEARCH (debounced typeahead)
        // ================================================================

        /// <summary>
        /// GET /Voucher/SearchProducts?q=keyword
        /// Trả về tối đa 5 sản phẩm khớp (có hỗ trợ accent insensitive cơ bản).
        /// </summary>
        [HttpGet]
        public JsonResult SearchProducts(string q)
        {
            if (string.IsNullOrWhiteSpace(q))
                return Json(new { results = new object[0] }, JsonRequestBehavior.AllowGet);

            q = q.Trim();
            string normalized = NormalizeVietnamese(q.ToLower());

            try
            {
                var products = db.products
                    .Where(p => p.status)
                    .ToList()
                    .Where(p => NormalizeVietnamese((p.name ?? "").ToLower()).Contains(normalized) ||
                                NormalizeVietnamese((p.description ?? "").ToLower()).Contains(normalized))
                    .OrderByDescending(p => p.is_featured)
                    .ThenBy(p => p.name)
                    .Take(5)
                    .Select(p => new
                    {
                        id = p.id,
                        name = p.name,
                        price = p.price.ToString("N0", Vi) + " ₫",
                        url = Url.Action("Details", "SanPham", new { id = p.id })
                    })
                    .ToList();

                return Json(new { results = products }, JsonRequestBehavior.AllowGet);
            }
            catch
            {
                return Json(new { results = new object[0] }, JsonRequestBehavior.AllowGet);
            }
        }

        // ================================================================
        // HELPERS
        // ================================================================

        private static string NormalizeVietnamese(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var map = new[]
            {
                new[]{"à","á","â","ã","ä","å","ă","ắ","ặ","ẳ","ẵ","ắ","ấ","ầ","ẩ","ẫ","ậ"},
                new[]{"è","é","ê","ë","ě","ề","ế","ệ","ể","ễ"},
                new[]{"ì","í","î","ï"},
                new[]{"ò","ó","ô","õ","ö","ø","ờ","ớ","ợ","ở","ỡ","ồ","ố","ộ","ổ","ỗ"},
                new[]{"ù","ú","û","ü","ừ","ứ","ự","ử","ữ","ư"},
                new[]{"ỳ","ý","ỷ","ỹ","ỵ"},
                new[]{"đ"},
            };
            string[] targets = { "a", "e", "i", "o", "u", "y", "d" };

            var result = new System.Text.StringBuilder(s);
            for (int g = 0; g < map.Length; g++)
            {
                foreach (var ch in map[g])
                {
                    result.Replace(ch, targets[g]);
                }
            }
            return result.ToString();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
