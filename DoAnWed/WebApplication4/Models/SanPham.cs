using System;
using System.Collections.Generic;

namespace WebApplication4.Models
{
    // Partial class mở rộng cho entity products từ Entity Framework
    public partial class products
    {
        // Tên danh mục (fallback nếu navigation property null)
        public string CategoryName => categories != null ? categories.name : "Trà sữa";

        // Định dạng tiền tệ
        public string FormattedPrice => price.ToString("N0") + " đ";
    }

    // ViewModel cho trang chủ kết hợp dữ liệu EF từ products và categories (Phần 2)
    public class TrangChuViewModel
    {
        public List<products> SanPhamBanChay { get; set; }
        public List<products> SanPhamMoi { get; set; }
        public List<products> TatCaSanPham { get; set; }
        public List<categories> DanhMucNoiBat { get; set; }
        public Dictionary<int, ProductSocialStats> ProductStats { get; set; } = new Dictionary<int, ProductSocialStats>();
    }

    // ViewModel cho trang danh sách sản phẩm & bộ lọc (Phần 3)
    public class DanhSachSanPhamViewModel
    {
        public List<products> DanhSachSanPham { get; set; }
        public List<categories> DanhMuc { get; set; }
        public int? MaLoaiHienTai { get; set; }
        public string TenLoaiHienTai { get; set; }
        public string TuKhoa { get; set; }
        public string Sort { get; set; }
        public string MucGia { get; set; }
        public int TongSoSanPham { get; set; }
        public int TrangHienTai { get; set; }
        public int TongSoTrang { get; set; }
        public Dictionary<int, ProductSocialStats> ProductStats { get; set; } = new Dictionary<int, ProductSocialStats>();
    }

    // Thống kê lượt bán và đánh giá sao của sản phẩm
    public class ProductSocialStats
    {
        public int ProductId { get; set; }
        public int SoldCount { get; set; }
        public int ReviewCount { get; set; }
        public double AverageRating { get; set; }
    }

    // Một dòng đánh giá của khách hàng
    public class ProductReviewItemViewModel
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public int UserId { get; set; }
        public string UserName { get; set; }
        public string UserInitial { get; set; }
        public int Rating { get; set; }
        public string Comment { get; set; }
        public bool IsVerifiedPurchase { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool IsOwner { get; set; }
        public string FormattedDate => (UpdatedAt ?? CreatedAt).ToString("dd/MM/yyyy HH:mm");
    }

    // Tổng hợp đánh giá & quyền viết đánh giá trên trang Chi tiết sản phẩm
    public class ProductReviewSummaryViewModel
    {
        public int ProductId { get; set; }
        public int SoldCount { get; set; }
        public double AverageRating { get; set; }
        public int TotalReviews { get; set; }
        public int[] StarCounts { get; set; } = new int[6]; // index 1..5
        public List<ProductReviewItemViewModel> Reviews { get; set; } = new List<ProductReviewItemViewModel>();
        public ProductReviewItemViewModel CurrentUserReview { get; set; }
        public bool HasPurchased { get; set; }
        public bool IsLoggedIn { get; set; }
        public bool CanDeleteAny { get; set; }
        public int? SelectedStarFilter { get; set; }
    }

    // Model cho Tùy chọn Size (Phần 4)
    public class TuyChonSize
    {
        public int Id { get; set; }
        public string MaSize { get; set; }
        public string TenSize { get; set; }
        public decimal GiaCongThem { get; set; }
        public bool MacDinh { get; set; }
    }

    // Model cho Tùy chọn Topping (Phần 4)
    public class TuyChonTopping
    {
        public int Id { get; set; }
        public string TenTopping { get; set; }
        public decimal Gia { get; set; }
        public string HinhAnh { get; set; }
    }

    // ViewModel cho trang Chi tiết sản phẩm & Tùy chọn món (Phần 4 - TV2)
    public class ChiTietSanPhamViewModel
    {
        public products SanPham { get; set; }
        public List<products> SanPhamLienQuan { get; set; }
        public List<TuyChonSize> DanhSachSize { get; set; }
        public List<TuyChonTopping> DanhSachTopping { get; set; }
        public List<string> DanhSachDuong { get; set; }
        public List<string> DanhSachDa { get; set; }
        public ProductReviewSummaryViewModel ReviewSummary { get; set; }
        public Dictionary<int, ProductSocialStats> RelatedProductStats { get; set; } = new Dictionary<int, ProductSocialStats>();
    }
}
