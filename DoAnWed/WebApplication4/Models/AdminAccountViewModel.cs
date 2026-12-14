using System;
using System.ComponentModel.DataAnnotations;

namespace WebApplication4.Models
{
    // ==================== MODEL DANH SÁCH ADMIN ====================
    public class AdminAccountListViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string Phone { get; set; }
        public bool Status { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // ==================== MODEL THÔNG TIN CHUNG ====================
    public class AdminAccountInfoViewModel
    {
        [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
        [StringLength(100, ErrorMessage = "Họ tên tối đa 100 ký tự.")]
        [Display(Name = "Họ và tên")]
        public string Name { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập email.")]
        [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
        [StringLength(150, ErrorMessage = "Email tối đa 150 ký tự.")]
        [Display(Name = "Email")]
        public string Email { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập số điện thoại.")]
        [StringLength(15)]
        [RegularExpression(@"^0[0-9]{9}$",
            ErrorMessage = "Số điện thoại phải gồm 10 chữ số và bắt đầu bằng số 0.")]
        [Display(Name = "Số điện thoại")]
        public string Phone { get; set; }
    }

    // ==================== MODEL THÊM ADMIN ====================
    public class AdminCreateViewModel : AdminAccountInfoViewModel
    {
        [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
        [StringLength(128, MinimumLength = 8,
            ErrorMessage = "Mật khẩu phải từ 8 đến 128 ký tự.")]
        [DataType(DataType.Password)]
        [Display(Name = "Mật khẩu")]
        public string Password { get; set; }

        [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu.")]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
        [Display(Name = "Xác nhận mật khẩu")]
        public string ConfirmPassword { get; set; }

        [Display(Name = "Kích hoạt tài khoản")]
        public bool Status { get; set; }
    }

    // ==================== MODEL CHỈNH SỬA ADMIN ====================
    public class AdminEditViewModel : AdminAccountInfoViewModel
    {
        public int Id { get; set; }
    }

    // ==================== MODEL ĐẶT LẠI MẬT KHẨU ====================
    public class AdminResetPasswordViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
        [StringLength(128, MinimumLength = 8,
            ErrorMessage = "Mật khẩu phải từ 8 đến 128 ký tự.")]
        [DataType(DataType.Password)]
        [Display(Name = "Mật khẩu mới")]
        public string Password { get; set; }

        [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
        [Compare("Password", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
        [DataType(DataType.Password)]
        [Display(Name = "Xác nhận mật khẩu mới")]
        public string ConfirmPassword { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập mật khẩu của Admin đang đăng nhập.")]
        [DataType(DataType.Password)]
        [Display(Name = "Mật khẩu hiện tại của bạn")]
        public string CurrentAdminPassword { get; set; }
    }
}