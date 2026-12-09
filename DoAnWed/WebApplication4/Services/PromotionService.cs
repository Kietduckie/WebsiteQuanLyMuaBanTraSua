using System;
using System.Globalization;
using System.Linq;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    public class PromotionApplyResult
    {
        public bool IsValid { get; set; }
        public string Message { get; set; }
        public int? PromotionId { get; set; }
        public string Code { get; set; }
        public string DiscountType { get; set; }
        public decimal Subtotal { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TotalAfterDiscount { get; set; }
        public promotions Promotion { get; set; }
    }

    public static class PromotionService
    {
        private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

        /// <summary>
        /// Xem trước kết quả áp dụng mã khuyến mãi (KHÔNG tăng used_count).
        /// TV3 dùng hàm này ở bước nhập mã tại giỏ hàng / GET Checkout.
        /// </summary>
        public static PromotionApplyResult PreviewPromotion(
            QuanLyMuaBanTraSuaEntities db,
            string code,
            decimal subtotal,
            DateTime? asOf = null,
            int? promotionId = null,
            bool lockForUpdate = false)
        {
            decimal safeSubtotal = Math.Max(0m, subtotal);

            if (db == null)
            {
                return InvalidResult(safeSubtotal, "Không thể kết nối dữ liệu khuyến mãi.");
            }

            string normalizedCode = NormalizeCode(code);
            if (string.IsNullOrEmpty(normalizedCode))
            {
                return InvalidResult(safeSubtotal, "Vui lòng nhập mã khuyến mãi.");
            }

            var promo = lockForUpdate && promotionId.HasValue
                ? db.Database.SqlQuery<promotions>(
                    "SELECT * FROM promotions WITH (UPDLOCK, ROWLOCK) WHERE id = @p0 AND UPPER(code) = @p1",
                    promotionId.Value, normalizedCode).SingleOrDefault()
                : db.promotions.AsNoTracking().FirstOrDefault(p => p.code.ToUpper() == normalizedCode &&
                    (!promotionId.HasValue || p.id == promotionId.Value));
            if (promo == null)
            {
                return InvalidResult(safeSubtotal, $"Mã khuyến mãi \"{normalizedCode}\" không tồn tại.");
            }

            if (!promo.status)
            {
                return InvalidResult(safeSubtotal, $"Mã khuyến mãi \"{normalizedCode}\" hiện đang tắt.");
            }

            DateTime current = asOf ?? DateTime.Now;
            DateTime startInclusive = promo.start_date.Date;

            if (current < startInclusive)
            {
                return InvalidResult(
                    safeSubtotal,
                    $"Mã \"{normalizedCode}\" chỉ áp dụng từ ngày {promo.start_date:dd/MM/yyyy}.");
            }

            if (current.Date > promo.end_date.Date)
            {
                return InvalidResult(
                    safeSubtotal,
                    $"Mã \"{normalizedCode}\" đã hết hạn sau ngày {promo.end_date:dd/MM/yyyy}.");
            }

            if (promo.usage_limit.HasValue && promo.used_count >= promo.usage_limit.Value)
            {
                return InvalidResult(safeSubtotal, $"Mã \"{normalizedCode}\" đã hết lượt sử dụng.");
            }

            if (safeSubtotal < promo.min_order_amount)
            {
                return InvalidResult(
                    safeSubtotal,
                    $"Đơn hàng cần tối thiểu {promo.min_order_amount.ToString("N0", ViCulture)} ₫ để dùng mã \"{normalizedCode}\".");
            }

            string type = (promo.discount_type ?? string.Empty).Trim().ToLowerInvariant();
            if (IsShippingDiscountType(type))
            {
                type = "ship";
            }

            decimal discount;

            if (type == "percent")
            {
                if (promo.discount_value <= 0m || promo.discount_value > 100m)
                {
                    return InvalidResult(safeSubtotal, "Cấu hình phần trăm giảm của mã không hợp lệ.");
                }

                discount = Math.Round(safeSubtotal * (promo.discount_value / 100m), 0, MidpointRounding.AwayFromZero);
                if (promo.max_discount_amount.HasValue && promo.max_discount_amount.Value >= 0m)
                {
                    discount = Math.Min(discount, promo.max_discount_amount.Value);
                }
            }
            else if (type == "amount")
            {
                if (promo.discount_value <= 0m)
                {
                    return InvalidResult(safeSubtotal, "Cấu hình số tiền giảm của mã không hợp lệ.");
                }

                discount = promo.discount_value;
                if (promo.max_discount_amount.HasValue && promo.max_discount_amount.Value >= 0m)
                {
                    discount = Math.Min(discount, promo.max_discount_amount.Value);
                }
            }
            else if (type == "ship")
            {
                decimal limit = promo.max_discount_amount ?? promo.discount_value;
                discount = limit > 0m ? Math.Min(limit, ThanhToan.StandardShippingFee) : ThanhToan.StandardShippingFee;
            }
            else
            {
                return InvalidResult(safeSubtotal, "Loại khuyến mãi không được hỗ trợ.");
            }

            if (type != "ship")
            {
                discount = Math.Max(0m, Math.Min(discount, safeSubtotal));
            }
            decimal totalAfterDiscount = type == "ship" ? safeSubtotal : safeSubtotal - discount;

            return new PromotionApplyResult
            {
                IsValid = true,
                Message = $"Áp dụng mã {normalizedCode} thành công, giảm {discount.ToString("N0", ViCulture)} ₫.",
                PromotionId = promo.id,
                Code = normalizedCode,
                DiscountType = type,
                Subtotal = safeSubtotal,
                DiscountAmount = discount,
                TotalAfterDiscount = totalAfterDiscount,
                Promotion = promo
            };
        }

        /// <summary>
        /// Kiểm tra lại mã khuyến mãi và tăng used_count nguyên tử bên trong transaction tạo đơn hàng của TV3.
        /// Nếu hợp lệ, TV3 gán:
        /// - order.promotion_id = result.PromotionId
        /// - order.discount_amount = result.DiscountAmount
        /// - order.total = result.TotalAfterDiscount (hoặc cộng thêm phí ship nếu có)
        /// </summary>
        public static PromotionApplyResult ApplyPromotionInTransaction(
            QuanLyMuaBanTraSuaEntities db,
            string code,
            decimal subtotal,
            DateTime? asOf = null,
            int? promotionId = null)
        {
            DateTime current = asOf ?? DateTime.Now;
            var preview = PreviewPromotion(db, code, subtotal, current, promotionId, lockForUpdate: true);
            if (!preview.IsValid || !preview.PromotionId.HasValue)
            {
                return preview;
            }

            DateTime currentDate = current.Date;
            int rowsAffected = db.Database.ExecuteSqlCommand(
                @"UPDATE promotions
                  SET used_count = used_count + 1
                  WHERE id = @p0
                    AND status = 1
                    AND start_date < @p1
                    AND end_date >= @p2
                    AND (usage_limit IS NULL OR used_count < usage_limit)",
                preview.PromotionId.Value,
                currentDate.AddDays(1),
                currentDate);

            if (rowsAffected == 0)
            {
                return InvalidResult(
                    Math.Max(0m, subtotal),
                    $"Mã \"{preview.Code}\" vừa hết lượt sử dụng hoặc không còn hiệu lực.");
            }

            return preview;
        }

        public static string NormalizeCode(string code)
        {
            return (code ?? string.Empty).Trim().ToUpperInvariant();
        }

        public static bool IsShippingDiscountType(string type)
        {
            type = type?.Trim();
            return string.Equals(type, "ship", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "freeship", StringComparison.OrdinalIgnoreCase);
        }

        private static PromotionApplyResult InvalidResult(decimal subtotal, string message)
        {
            return new PromotionApplyResult
            {
                IsValid = false,
                Message = message,
                PromotionId = null,
                Code = null,
                DiscountType = null,
                Subtotal = subtotal,
                DiscountAmount = 0m,
                TotalAfterDiscount = subtotal,
                Promotion = null
            };
        }
    }
}
