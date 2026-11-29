using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Web;
using System.Web.Mvc;
using WebApplication4.Helpers;

namespace WebApplication4.Models
{
    public class SanPhamAdminIndexViewModel
    {
        public List<products> DanhSachSanPham { get; set; }
        public List<categories> DanhMuc { get; set; }
        public string TuKhoa { get; set; }
        public int? MaLoai { get; set; }
        public string TrangThai { get; set; }
    }

    [ModelBinder(typeof(FlexibleDecimalViewModelBinder))]
    public class SanPhamAdminFormViewModel
    {
        public int id { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn danh mục.")]
        [Display(Name = "Danh mục")]
        public int category_id { get; set; }

        [Required(ErrorMessage = "Tên sản phẩm không được để trống.")]
        [StringLength(150, ErrorMessage = "Tên sản phẩm tối đa 150 ký tự.")]
        [Display(Name = "Tên sản phẩm")]
        public string name { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập giá bán.")]
        [Display(Name = "Giá bán (VNĐ)")]
        public decimal price { get; set; }

        public string current_image { get; set; }

        [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
        [Display(Name = "Mô tả")]
        public string description { get; set; }

        [Display(Name = "Trạng thái")]
        public bool status { get; set; } = true;

        [Display(Name = "Sản phẩm nổi bật")]
        public bool is_featured { get; set; }

        public HttpPostedFileBase ImageFile { get; set; }
    }
}
