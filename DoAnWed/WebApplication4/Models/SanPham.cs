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
        public List<StoreBanner> Banners { get; set; }
        public Dictionary<int, FlashSaleOffer> UuDaiDangChay { get; set; }
        public DateTime DongHoUtc { get; set; }
        public DateTime? DoiFlashSaleLucUtc { get; set; }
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
        public List<categories> DanhMuc { get; set; }
        public FlashSaleOffer UuDaiDangChay { get; set; }
        public List<products> SanPhamLienQuan { get; set; }
        public List<TuyChonSize> DanhSachSize { get; set; }
        public List<TuyChonTopping> DanhSachTopping { get; set; }
        public List<string> DanhSachDuong { get; set; }
        public List<string> DanhSachDa { get; set; }
        public ProductReviewSummaryViewModel ReviewSummary { get; set; }
        public Dictionary<int, ProductSocialStats> RelatedProductStats { get; set; } = new Dictionary<int, ProductSocialStats>();
    }

    internal static class CatalogSampleData
    {
        // Dữ liệu mẫu dự phòng đồng bộ 22 món khớp với thư mục Images
        internal static List<categories> GetCategories()
        {
            return new List<categories>
            {
                new categories { id = 1, name = "Trà sữa", description = "Các loại trà sữa thơm béo chuẩn vị", status = true },
                new categories { id = 2, name = "Trà trái cây", description = "Trà trái cây tươi mát thanh nhiệt", status = true },
                new categories { id = 3, name = "Cà phê", description = "Cà phê đậm vị truyền thống và hiện đại", status = true },
                new categories { id = 4, name = "Topping thêm", description = "Topping dẻo dai béo ngậy nấu mới mỗi ngày", status = true }
            };
        }

        internal static List<products> GetProducts()
        {
            var cats = GetCategories();
            var cat1 = cats[0];
            var cat2 = cats[1];
            var cat3 = cats[2];
            var cat4 = cats[3];

            return new List<products>
            {
                // Trà sữa (Cat 1)
                new products { id = 1, name = "Trà sữa truyền thống", price = 30000, image = "TraSuaTruyenThong.jpg", description = "Trà sữa thơm béo chuẩn vị truyền thống pha từ hồng trà nguyên lá.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 2, name = "Trà sữa Matcha", price = 35000, image = "TraSuaMatCha.jpg", description = "Matcha Nhật Bản thơm dịu ngọt mát đậm đà tinh túy trà xanh.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 3, name = "Trà sữa Ô Long Nướng", price = 39000, image = "TraSuaOLongNuong.jpg", description = "Vị trà ô long nướng thơm lừng kết hợp cốt sữa đậm đà ngậy béo.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 4, name = "Trà sữa trân châu đường đen", price = 38000, image = "TraSuaTranChauDuongDen.jpg", description = "Trà sữa béo ngậy kèm trân châu nấu đường đen dẻo bùi chuẩn vị Đài Loan.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 5, name = "Trà sữa khoai môn", price = 35000, image = "TraSuaKhoaiMon.jpg", description = "Hương khoai môn bùi bùi thơm ngon khó cưỡng màu tím dịu mắt.", is_featured = false, status = true, category_id = 1, categories = cat1 },
                new products { id = 6, name = "Trà sữa Thái xanh", price = 32000, image = "TraSuaThaiXanh.jpg", description = "Trà thái xanh thanh mát thơm nồng hương hoa hồi thảo mộc.", is_featured = false, status = true, category_id = 1, categories = cat1 },
                new products { id = 7, name = "Trà sữa Socola", price = 36000, image = "TraSuaSocola.jpg", description = "Socola Bỉ nguyên chất đậm đà hòa quyện trà sữa ngọt ngào khó quên.", is_featured = false, status = true, category_id = 1, categories = cat1 },

                // Trà trái cây (Cat 2)
                new products { id = 8, name = "Trà đào cam sả", price = 32000, image = "TraDaoCamSa.jpg", description = "Trà đào thanh mát miếng đào giòn sần sật hương cam sả thơm nồng.", is_featured = true, status = true, category_id = 2, categories = cat2 },
                new products { id = 9, name = "Trà vải thanh mát", price = 30000, image = "TraVaiThanhMat.jpg", description = "Trà vải ngọt thanh dịu mát cho ngày hè tràn đầy năng lượng.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 10, name = "Trà xoài nhiệt đới", price = 35000, image = "TraXoai.jpg", description = "Trà xoài thơm lừng hòa quyện cùng cốt trà lài thanh khiết sảng khoái.", is_featured = true, status = true, category_id = 2, categories = cat2 },
                new products { id = 11, name = "Trà chanh dây tươi", price = 30000, image = "TraChanhDay.jpg", description = "Vị chua ngọt sảng khoái đánh tan cơn khát ngày nắng nóng.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 12, name = "Trà ổi hồng", price = 34000, image = "TraOiHong.jpg", description = "Hương ổi hồng ngọt dịu thơm ngát màu sắc bắt mắt tươi trẻ.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 13, name = "Trà dâu tây tươi", price = 35000, image = "TraDau.jpg", description = "Dâu tây tươi mọng nước chua chua ngọt ngọt tràn đầy vitamin C.", is_featured = true, status = true, category_id = 2, categories = cat2 },

                // Cà phê (Cat 3)
                new products { id = 14, name = "Cà phê sữa đá", price = 28000, image = "CaPheSuaDa.jpg", description = "Cà phê Robusta Đắk Lắk đậm vị hòa quyện sữa đặc béo ngậy.", is_featured = true, status = true, category_id = 3, categories = cat3 },
                new products { id = 15, name = "Cà phê đen đá", price = 25000, image = "CaPheDen.jpg", description = "Đậm đà hương vị cà phê phin truyền thống cho buổi sáng tỉnh táo.", is_featured = false, status = true, category_id = 3, categories = cat3 },
                new products { id = 16, name = "Bạc xỉu 3 tầng", price = 29000, image = "BacXiu.jpg", description = "Vị ngọt béo từ sữa hòa quyện chút đắng cà phê hài hòa tinh tế.", is_featured = true, status = true, category_id = 3, categories = cat3 },
                new products { id = 17, name = "Cà phê muối", price = 32000, image = "CaPheMuoi.jpg", description = "Lớp kem muối béo mặn hòa tan cà phê đậm đà thơm béo độc đáo.", is_featured = false, status = true, category_id = 3, categories = cat3 },

                // Topping (Cat 4)
                new products { id = 18, name = "Trân châu đen dẻo", price = 8000, image = "TranChauDen.jpg", description = "Trân châu truyền thống dai dai dẻo dẻo thơm mùi mật ong.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 19, name = "Trân châu trắng giòn", price = 10000, image = "TranChauTrang.jpg", description = "Trân châu trắng giòn sần sật vui miệng vị ngọt dịu nhẹ.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 20, name = "Pudding trứng", price = 10000, image = "puudingTrung.jpg", description = "Pudding mềm mịn béo ngậy tan ngay đầu lưỡi chuẩn vị bánh flan.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 21, name = "Thạch trái cây", price = 8000, image = "ThachTraiCay.jpg", description = "Thạch thanh mát nhiều hương vị trái cây giòn dai thơm lừng.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 22, name = "Kem Cheese Macchiato", price = 12000, image = "KemChesse.jpg", description = "Lớp kem phô mai béo mặn sánh mịn phủ trên ly trà béo ngậy khó cưỡng.", is_featured = false, status = true, category_id = 4, categories = cat4 }
            };
        }
    }
}
