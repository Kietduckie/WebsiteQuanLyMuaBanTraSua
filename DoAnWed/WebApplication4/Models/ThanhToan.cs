using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace WebApplication4.Models
{
    public class ThanhToan
    {
        public const decimal StandardShippingFee = 15000m;

        [Required(ErrorMessage = "Vui lòng nhập tên người nhận")]
        [StringLength(100, ErrorMessage = "Tên người nhận tối đa 100 ký tự")]
        public string ReceiverName { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập số điện thoại")]
        [StringLength(15, ErrorMessage = "Số điện thoại tối đa 15 ký tự")]
        public string Phone { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ giao hàng")]
        [StringLength(255, ErrorMessage = "Địa chỉ giao hàng tối đa 255 ký tự")]
        public string DeliveryAddress { get; set; }

        [StringLength(200, ErrorMessage = "Ghi chú đơn hàng tối đa 200 ký tự")]
        public string OrderNote { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn phương thức thanh toán")]
        public string PaymentMethod { get; set; } = "COD";
        public Guid CheckoutKey { get; set; }

        public string AppliedVoucherCode { get; set; }
        public string VoucherType { get; set; }

        public decimal Subtotal { get; set; }
        public decimal ShippingFee { get; set; } = StandardShippingFee;
        public decimal ShippingDiscount { get; set; }
        public decimal ItemDiscount { get; set; }

        public decimal TotalDiscount => ItemDiscount + ShippingDiscount;
        public decimal FinalTotal => Math.Max(0m, Subtotal - ItemDiscount) + Math.Max(0m, ShippingFee - ShippingDiscount);

        public List<GioHang> CartItems { get; set; } = new List<GioHang>();
    }
}
