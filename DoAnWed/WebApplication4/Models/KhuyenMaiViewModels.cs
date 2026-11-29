using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Web.Mvc;
using WebApplication4.Helpers;

namespace WebApplication4.Models
{
    public class KhuyenMaiIndexViewModel
    {
        public List<promotions> DanhSachKhuyenMai { get; set; }
        public string TuKhoa { get; set; }
        public string TrangThai { get; set; }
    }

    [ModelBinder(typeof(FlexibleDecimalViewModelBinder))]
    public class KhuyenMaiFormViewModel
    {
        public int id { get; set; }

        [Required(ErrorMessage = "Mã khuyến mãi không được để trống.")]
        [StringLength(30, ErrorMessage = "Mã khuyến mãi tối đa 30 ký tự.")]
        [Display(Name = "Mã khuyến mãi")]
        public string code { get; set; }

        [StringLength(255, ErrorMessage = "Mô tả tối đa 255 ký tự.")]
        [Display(Name = "Mô tả")]
        public string description { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn loại giảm giá.")]
        [Display(Name = "Loại giảm giá")]
        public string discount_type { get; set; } = "percent";

        [Required(ErrorMessage = "Vui lòng nhập giá trị giảm.")]
        [Display(Name = "Giá trị giảm")]
        public decimal discount_value { get; set; }

        [Display(Name = "Đơn tối thiểu (VNĐ)")]
        public decimal min_order_amount { get; set; }

        [Display(Name = "Giảm tối đa (VNĐ)")]
        public decimal? max_discount_amount { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn ngày bắt đầu.")]
        [Display(Name = "Ngày bắt đầu")]
        public string start_date_input { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn ngày kết thúc.")]
        [Display(Name = "Ngày kết thúc")]
        public string end_date_input { get; set; }

        [Display(Name = "Giới hạn lượt dùng")]
        public int? usage_limit { get; set; }

        public int used_count { get; set; }

        [Display(Name = "Trạng thái")]
        public bool status { get; set; } = true;
    }
}
