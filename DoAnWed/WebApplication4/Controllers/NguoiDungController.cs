using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Mvc;
using System.Web.Script.Serialization;
using System.Net;
using System.Net.Mail;
using System.Configuration;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class NguoiDungController : Controller
    {
        private QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();

        // MÃ HÓA MẬT KHẨU
        private string MaHoaMatKhau(string password)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] bytes = sha256.ComputeHash(
                    Encoding.UTF8.GetBytes(password));

                StringBuilder builder = new StringBuilder();

                foreach (byte b in bytes)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        // TẠO MÃ OTP NGẪU NHIÊN
        private string TaoOTP()
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                byte[] bytes = new byte[4];
                uint number;

                do
                {
                    rng.GetBytes(bytes);
                    number = BitConverter.ToUInt32(bytes, 0);
                }
                while (number >= 4294800000U);

                return (100000U + number % 900000U).ToString();
            }
        }

        // GỬI MÃ OTP QUA EMAIL
        private void GuiEmailOTP(string email, string otp)
        {
            string senderEmail = ConfigurationManager.AppSettings["EmailSender"];
            string senderPassword = ConfigurationManager.AppSettings["EmailPassword"];

            if (string.IsNullOrWhiteSpace(senderEmail) ||
                string.IsNullOrWhiteSpace(senderPassword))
            {
                throw new InvalidOperationException(
                    "Chưa cấu hình tài khoản gửi email.");
            }

            using (MailMessage mail = new MailMessage())
            {
                mail.From = new MailAddress(senderEmail, "MILK TEA STORE");
                mail.To.Add(email);
                mail.Subject = "Mã xác thực đặt lại mật khẩu - Milk Tea";
                mail.IsBodyHtml = true;
                mail.SubjectEncoding = Encoding.UTF8;
                mail.BodyEncoding = Encoding.UTF8;

                mail.Body = @"
                    <div style='font-family:Arial;background:#f5eee7;padding:25px'>
                        <div style='max-width:500px;margin:auto;background:white;
                                    padding:30px;border-radius:15px'>
                            <h2 style='color:#795238;text-align:center'>
                                MILK TEA STORE
                            </h2>
                            <h3>Yêu cầu đặt lại mật khẩu</h3>
                            <p>Bạn vừa yêu cầu đặt lại mật khẩu tài khoản.</p>
                            <p>Mã xác thực của bạn là:</p>
                            <div style='background:#f5eee7;color:#795238;
                                        font-size:32px;font-weight:bold;
                                        letter-spacing:8px;text-align:center;
                                        padding:20px;border-radius:10px'>"
                                + otp +
                            @"</div>
                            <p>Mã OTP có hiệu lực trong 5 phút.</p>
                            <p>Vui lòng không chia sẻ mã này với bất kỳ ai.</p>
                            <p>Nếu bạn không yêu cầu đổi mật khẩu,
                               hãy bỏ qua email này.</p>
                            <hr style='border:0;border-top:1px solid #eee'>
                            <p style='font-size:12px;color:#888;text-align:center'>
                                Milk Tea Store - Ngọt ngào mỗi ngày
                            </p>
                        </div>
                    </div>";

                using (SmtpClient smtp = new SmtpClient("smtp.gmail.com", 587))
                {
                    smtp.EnableSsl = true;
                    smtp.UseDefaultCredentials = false;
                    smtp.Credentials = new NetworkCredential(
                        senderEmail, senderPassword);
                    smtp.Timeout = 20000;
                    smtp.Send(mail);
                }
            }
        }

        // XÓA THÔNG TIN OTP
        private void XoaOTP()
        {
            Session.Remove("ResetEmail");
            Session.Remove("ResetOTP");
            Session.Remove("ResetOTPExpire");
            Session.Remove("ResetOTPAttempts");
            Session.Remove("ResetUserId");
            Session.Remove("ResetPasswordHash");
        }

        // ĐĂNG KÝ - GET
        [HttpGet]
        public ActionResult DangKy()
        {
            return View();
        }

        // ĐĂNG KÝ - POST
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DangKy(
            string name,
            string email,
            string phone,
            string password,
            string confirmPassword)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error =
                    "Vui lòng nhập đầy đủ họ tên, email và mật khẩu.";
                return View();
            }

            if (password != confirmPassword)
            {
                ViewBag.Error = "Mật khẩu xác nhận không khớp.";
                return View();
            }

            email = email.Trim();

            bool emailTonTai = db.users.Any(u => u.email == email);

            if (emailTonTai)
            {
                ViewBag.Error =
                    "Email này đã được sử dụng. Vui lòng chọn email khác.";
                return View();
            }

            users newUser = new users
            {
                name = name.Trim(),
                email = email,
                phone = string.IsNullOrWhiteSpace(phone)
                    ? null
                    : phone.Trim(),
                password_hash = MaHoaMatKhau(password),
                role = "customer",
                status = true,
                created_at = DateTime.Now
            };

            db.users.Add(newUser);
            db.SaveChanges();

            TempData["Success"] =
                "Đăng ký tài khoản thành công! Vui lòng đăng nhập.";

            return RedirectToAction("DangNhap");
        }

        // ĐĂNG NHẬP - GET
        [HttpGet]
        public ActionResult DangNhap(string returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }

        // ĐĂNG NHẬP - POST
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DangNhap(string email, string password, string returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Vui lòng nhập email và mật khẩu.";
                return View();
            }

            email = email.Trim();
            string hashedPassword = MaHoaMatKhau(password);

            var taiKhoan = db.users.FirstOrDefault(
                u => u.email == email &&
                     u.password_hash == hashedPassword);

            if (taiKhoan == null)
            {
                ViewBag.Error = "Email hoặc mật khẩu không chính xác.";
                return View();
            }

            if (!taiKhoan.status)
            {
                ViewBag.Error = "Tài khoản của bạn đã bị khóa.";
                return View();
            }

            XoaOTP();

            // Lưu đúng định dạng JSON mà LayoutPage.cshtml đang đọc
            Session["TaiKhoan"] = new JavaScriptSerializer().Serialize(new
            {
                id = taiKhoan.id,
                name = taiKhoan.name,
                role = taiKhoan.role,
                email = taiKhoan.email,
                phone = taiKhoan.phone
            });

            Session["UserId"] = taiKhoan.id;
            Session["UserName"] = taiKhoan.name;
            Session["UserRole"] = taiKhoan.role;

            // Gộp giỏ khách và ví voucher khách trước khi đăng nhập (nếu có) và đồng bộ badge giỏ hàng
            CartService.MergeGuestCartOnLogin(db, Session, taiKhoan.id);
            VoucherService.MergeGuestVouchersOnLogin(db, HttpContext, taiKhoan.id);

            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            if (taiKhoan.role == "admin")
            {
                return RedirectToAction("Index", "DanhMuc");
            }

            return RedirectToAction("Index", "TrangChu");
        }

        // QUÊN MẬT KHẨU - GET
        [HttpGet]
        public ActionResult QuenMatKhau()
        {
            if (Session["ResetOTPExpire"] != null &&
                DateTime.UtcNow >= (DateTime)Session["ResetOTPExpire"])
            {
                XoaOTP();
            }

            return View();
        }

        // GỬI MÃ OTP
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult GuiOTP(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                TempData["Error"] = "Vui lòng nhập địa chỉ email.";
                return RedirectToAction("QuenMatKhau");
            }

            email = email.Trim();

            try
            {
                var diaChiEmail = new MailAddress(email);

                if (diaChiEmail.Address != email)
                {
                    throw new FormatException();
                }
            }
            catch (FormatException)
            {
                TempData["Error"] = "Địa chỉ email không hợp lệ.";
                return RedirectToAction("QuenMatKhau");
            }

            // GIỚI HẠN GỬI LẠI OTP TRONG SESSION
            if (Session["LastOTPSent"] != null)
            {
                DateTime lastSent = (DateTime)Session["LastOTPSent"];

                if (DateTime.UtcNow < lastSent.AddSeconds(60))
                {
                    TempData["Error"] =
                        "Vui lòng đợi 60 giây trước khi gửi lại mã OTP.";

                    return RedirectToAction("QuenMatKhau");
                }
            }

            Session["LastOTPSent"] = DateTime.UtcNow;

            XoaOTP();

            var taiKhoan = db.users.FirstOrDefault(
                u => u.email == email && u.status);

            string otp = TaoOTP();

            // KHÔNG TIẾT LỘ EMAIL CÓ TỒN TẠI HAY KHÔNG
            Session["ResetEmail"] = email;
            Session["ResetOTP"] = MaHoaMatKhau(otp);
            Session["ResetOTPExpire"] = DateTime.UtcNow.AddMinutes(5);
            Session["ResetOTPAttempts"] = 0;

            if (taiKhoan != null)
            {
                try
                {
                    GuiEmailOTP(taiKhoan.email, otp);

                    Session["ResetUserId"] = taiKhoan.id;
                    Session["ResetPasswordHash"] = taiKhoan.password_hash;
                    Session["ResetOTPExpire"] =
                        DateTime.UtcNow.AddMinutes(5);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceError(
                        "Lỗi gửi OTP: " + ex.GetType().Name);

                    XoaOTP();

                    TempData["Error"] =
                        "Không thể gửi email lúc này. Vui lòng thử lại sau.";

                    return RedirectToAction("QuenMatKhau");
                }
            }

            TempData["Success"] =
                "Nếu email hợp lệ và đã đăng ký, mã OTP sẽ được gửi. " +
                "Vui lòng kiểm tra hộp thư của bạn.";

            return RedirectToAction("QuenMatKhau");
        }

        // XÁC THỰC OTP VÀ ĐẶT LẠI MẬT KHẨU
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DatLaiMatKhau(
            string otp,
            string password,
            string confirmPassword)
        {
            if (Session["ResetEmail"] == null ||
                Session["ResetOTP"] == null ||
                Session["ResetOTPExpire"] == null)
            {
                TempData["Error"] =
                    "Phiên xác thực không tồn tại. Vui lòng gửi lại OTP.";

                XoaOTP();

                return RedirectToAction("QuenMatKhau");
            }

            DateTime expireTime = (DateTime)Session["ResetOTPExpire"];

            if (DateTime.UtcNow >= expireTime)
            {
                XoaOTP();

                TempData["Error"] =
                    "Mã OTP đã hết hạn. Vui lòng yêu cầu mã mới.";

                return RedirectToAction("QuenMatKhau");
            }

            int attempts = Convert.ToInt32(
                Session["ResetOTPAttempts"] ?? 0);

            if (attempts >= 5)
            {
                XoaOTP();

                TempData["Error"] =
                    "Bạn đã nhập sai OTP quá nhiều lần.";

                return RedirectToAction("QuenMatKhau");
            }

            if (string.IsNullOrWhiteSpace(otp) ||
                otp.Trim().Length != 6 ||
                !otp.Trim().All(c => c >= '0' && c <= '9') ||
                MaHoaMatKhau(otp.Trim()) !=
                    Session["ResetOTP"].ToString() ||
                Session["ResetUserId"] == null)
            {
                attempts++;
                Session["ResetOTPAttempts"] = attempts;

                if (attempts >= 5)
                {
                    XoaOTP();

                    TempData["Error"] =
                        "Bạn đã nhập sai OTP 5 lần. Vui lòng gửi lại mã.";
                }
                else
                {
                    TempData["Error"] =
                        "Mã OTP không chính xác. Bạn còn " +
                        (5 - attempts) + " lần thử.";
                }

                return RedirectToAction("QuenMatKhau");
            }

            if (string.IsNullOrWhiteSpace(password) ||
                password.Length < 8)
            {
                TempData["Error"] =
                    "Mật khẩu mới phải có ít nhất 8 ký tự.";

                return RedirectToAction("QuenMatKhau");
            }

            if (password != confirmPassword)
            {
                TempData["Error"] = "Mật khẩu xác nhận không khớp.";

                return RedirectToAction("QuenMatKhau");
            }

            int userId = Convert.ToInt32(Session["ResetUserId"]);
            string email = Session["ResetEmail"].ToString();
            string oldHash = Convert.ToString(Session["ResetPasswordHash"]);

            var taiKhoan = db.users.FirstOrDefault(
                u => u.id == userId &&
                     u.email == email &&
                     u.status);

            if (taiKhoan == null ||
                taiKhoan.password_hash != oldHash)
            {
                XoaOTP();

                TempData["Error"] =
                    "Yêu cầu không còn hợp lệ. Vui lòng gửi lại OTP.";

                return RedirectToAction("QuenMatKhau");
            }

            // CẬP NHẬT MẬT KHẨU MỚI VÀO DATABASE
            taiKhoan.password_hash = MaHoaMatKhau(password);

            db.SaveChanges();

            XoaOTP();

            TempData["Success"] =
                "Đặt lại mật khẩu thành công! " +
                "Vui lòng đăng nhập bằng mật khẩu mới.";

            return RedirectToAction("DangNhap");
        }

        // GỬI LẠI OTP
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult GuiLaiOTP()
        {
            string email = Convert.ToString(Session["ResetEmail"]);

            if (string.IsNullOrWhiteSpace(email))
            {
                return RedirectToAction("QuenMatKhau");
            }

            return GuiOTP(email);
        }

        // ĐỔI ĐỊA CHỈ EMAIL XÁC THỰC
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult DoiEmailOTP()
        {
            XoaOTP();

            return RedirectToAction("QuenMatKhau");
        }

        // ĐĂNG XUẤT
        public ActionResult DangXuat()
        {
            Session.Clear();
            Session.Abandon();

            return RedirectToAction("Index", "TrangChu");
        }

        // GIẢI PHÓNG KẾT NỐI DATABASE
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