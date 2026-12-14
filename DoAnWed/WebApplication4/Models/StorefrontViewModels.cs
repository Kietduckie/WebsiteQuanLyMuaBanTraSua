using System;
using System.Collections.Generic;
using System.Web.Mvc;

namespace WebApplication4.Models
{
    public class StoreBanner
    {
        public int Id { get; set; }
        public string AltText { get; set; }
        public string ImageUrl { get; set; }

        // Tạo đường dẫn ảnh từ URL đã lưu hoặc từ ảnh tải lên trong cơ sở dữ liệu.
        public string LayDuongDanAnh(UrlHelper url)
        {
            return ImageUrl == null ? url.Action("AnhBanner", "TrangChu", new { id = Id }) : url.Content(ImageUrl);
        }
    }

    public class BannerUpload
    {
        public byte[] Data { get; set; }
        public string ContentType { get; set; }
    }

    public class FlashSaleOffer
    {
        public int SaleId { get; set; }
        public int ProductId { get; set; }
        public string Name { get; set; }
        public string ProductName { get; set; }
        public decimal OriginalPrice { get; set; }
        public string DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public DateTime StartsUtc { get; set; }
        public DateTime EndsUtc { get; set; }

        // Giảm giá trên món gốc, làm tròn tới đồng và giới hạn giá thấp nhất là 0.
        public decimal TinhGiaSauGiam(decimal basePrice)
        {
            decimal salePrice = DiscountType == "percent"
                ? basePrice * (1 - DiscountValue / 100m)
                : basePrice - DiscountValue;
            return Math.Max(0m, Math.Min(basePrice, decimal.Round(salePrice, 0, MidpointRounding.AwayFromZero)));
        }
    }

    public class FlashSaleAdminViewModel
    {
        public string Name { get; set; }
        public string DiscountType { get; set; } = "percent";
        public string DiscountValue { get; set; }
        public string StartsAt { get; set; }
        public string EndsAt { get; set; }
        public bool StartNow { get; set; }
        public int[] ProductIds { get; set; } = new int[0];
        public List<products> Products { get; set; }
        public List<FlashSaleOffer> History { get; set; }
        public DateTime ServerUtc { get; set; }
    }
}
