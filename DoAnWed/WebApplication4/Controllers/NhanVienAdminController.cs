using System;
using System.Data;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Mvc;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public class NhanVienAdminController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db =
            new QuanLyMuaBanTraSuaEntities();

        // ==================== LẤY ID ADMIN ĐANG ĐĂNG NHẬP ====================
        private int CurrentAdminId
        {
            get
            {
                int id;
                return int.TryParse(
                    Convert.ToString(Session["UserId"]), out id)
                    ? id : 0;
            }
        }

        // ==================== KIỂM TRA QUYỀN QUẢN TRỊ ====================
        protected override void OnActionExecuting(
            ActionExecutingContext filterContext)
        {
            int adminId = CurrentAdminId;
            if (adminId <= 0)
            {
                filterContext.Result =
                    RedirectToAction("DangNhap", "NguoiDung");
                return;
            }

            var admin = db.users.AsNoTracking()
                .FirstOrDefault(u =>
                    u.id == adminId &&
                    u.role == "admin" &&
                    u.status);

            if (admin == null)
            {
                filterContext.Result =
                    new HttpStatusCodeResult(HttpStatusCode.Forbidden);
                return;
            }

            ViewBag.CurrentAdminId = adminId;
            base.OnActionExecuting(filterContext);
        }

        // ==================== DANH SÁCH TÀI KHOẢN ADMIN ====================
        [HttpGet]
        public ActionResult Index(
            string tuKhoa = "",
            string trangThai = "")
        {
            tuKhoa = (tuKhoa ?? "").Trim();
            trangThai = (trangThai ?? "").Trim().ToLowerInvariant();

            if (trangThai != "hoat-dong" &&
                trangThai != "bi-khoa")
            {
                trangThai = "";
            }

            var query = db.users
                .AsNoTracking()
                .Where(u => u.role == "admin")
                .AsQueryable();

            // Tìm kiếm theo mã, tên, email, số điện thoại
            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string keyword = tuKhoa.ToLowerInvariant();
                int parsedId;
                bool hasId = int.TryParse(
                    keyword.TrimStart('#'), out parsedId);

                query = query.Where(u =>
                    (hasId && u.id == parsedId) ||
                    (u.name != null &&
                     u.name.ToLower().Contains(keyword)) ||
                    (u.email != null &&
                     u.email.ToLower().Contains(keyword)) ||
                    (u.phone != null &&
                     u.phone.Contains(keyword)));
            }

            // Lọc trạng thái tài khoản
            if (trangThai == "hoat-dong")
            {
                query = query.Where(u => u.status);
            }
            else if (trangThai == "bi-khoa")
            {
                query = query.Where(u => !u.status);
            }

            int currentId = CurrentAdminId;

            // Tài khoản đang đăng nhập hiển thị đầu tiên
            var danhSach = query
                .OrderByDescending(u => u.id == currentId)
                .ThenByDescending(u => u.status)
                .ThenBy(u => u.id)
                .Select(u => new AdminAccountListViewModel
                {
                    Id = u.id,
                    Name = u.name,
                    Email = u.email,
                    Phone = u.phone,
                    Status = u.status,
                    CreatedAt = u.created_at
                })
                .ToList();

            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;
            ViewBag.CurrentAdminId = currentId;
            ViewBag.TongAdmin = db.users.Count(u =>
                u.role == "admin");

            return View(danhSach);
        }

        // ==================== GIAO DIỆN THÊM ADMIN ====================
        [HttpGet]
        public ActionResult Create()
        {
            return View(new AdminCreateViewModel
            {
                Status = true
            });
        }

        // ==================== XỬ LÝ THÊM ADMIN ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(AdminCreateViewModel model)
        {
            if (model == null)
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.BadRequest);
            }

            ValidateAccountInfo(model, null);

            // Kiểm tra mật khẩu
            if (string.IsNullOrWhiteSpace(model.Password))
            {
                ModelState.AddModelError(
                    "Password",
                    "Mật khẩu không được để trống.");
            }
            else if (model.Password.Length < 8 ||
                     model.Password.Length > 128)
            {
                ModelState.AddModelError(
                    "Password",
                    "Mật khẩu phải từ 8 đến 128 ký tự.");
            }

            // Kiểm tra mật khẩu xác nhận
            if (string.IsNullOrEmpty(model.ConfirmPassword))
            {
                ModelState.AddModelError(
                    "ConfirmPassword",
                    "Vui lòng xác nhận mật khẩu.");
            }
            else if (model.Password != model.ConfirmPassword)
            {
                ModelState.AddModelError(
                    "ConfirmPassword",
                    "Mật khẩu xác nhận không khớp.");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            try
            {
                var entity = new users
                {
                    name = (model.Name ?? "").Trim(),
                    email = (model.Email ?? "").Trim().ToLowerInvariant(),
                    phone = (model.Phone ?? "").Trim(),
                    password_hash = MaHoaMatKhau(model.Password),
                    role = "admin",
                    status = model.Status,
                    created_at = DateTime.Now
                };

                db.users.Add(entity);
                db.SaveChanges();
                TempData["SuccessMessage"] =
                    "Đã tạo tài khoản quản trị viên " +
                    entity.name + " thàn công.";

                return RedirectToAction("Index");
            }
            catch (DbUpdateException ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());

                ModelState.AddModelError(
                    "",
                    "Không thể tạo tài khoản. Email có thể đã tồn tại hoặc dữ liệu không hợp lệ.");

                return View(model);
            }
        }

        // ==================== GIAO DIỆN CHỈNH SỬA ====================
        [HttpGet]
        public ActionResult Edit(int? id)
        {
            if (!id.HasValue)
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.BadRequest);
            }

            var user = db.users.AsNoTracking()
                .FirstOrDefault(u =>
                    u.id == id.Value &&
                    u.role == "admin");

            if (user == null)
            {
                return HttpNotFound();
            }

            var model = new AdminEditViewModel
            {
                Id = user.id,
                Name = user.name,
                Email = user.email,
                Phone = user.phone
            };

            return View(model);
        }

        // ==================== XỬ LÝ CHỈNH SỬA ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(AdminEditViewModel model)
        {
            if (model == null)
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.BadRequest);
            }

            var user = db.users.FirstOrDefault(u =>
                u.id == model.Id &&
                u.role == "admin");

            if (user == null)
            {
                return HttpNotFound();
            }

            ValidateAccountInfo(model, user.id);

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            try
            {
                // Lưu họ tên đúng theo nội dung người dùng nhập
                user.name = (model.Name ?? "").Trim();
                user.email = (model.Email ?? "").Trim().ToLowerInvariant();
                user.phone = (model.Phone ?? "").Trim();

                db.SaveChanges();
                // Cập nhật Session nếu sửa tài khoản của chính mình
                if (user.id == CurrentAdminId)
                {
                    Session["UserName"] = user.name;
                    Session["UserEmail"] = user.email;
                    Session["UserPhone"] = user.phone;
                }

                TempData["SuccessMessage"] =
                    "Đã cập nhật thông tin tài khoản " +
                    user.name + " thành công.";

                return RedirectToAction("Index");
            }
            catch (DbUpdateException ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());

                ModelState.AddModelError(
                    "",
                    "Không thể cập nhật tài khoản. Vui lòng kiểm tra email và thử lại.");

                return View(model);
            }
        }

        // ==================== KHÓA / MỞ KHÓA TÀI KHOẢN ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(
            int id,
            bool? newStatus,
            string tuKhoa = "",
            string trangThai = "")
        {
            int currentId = CurrentAdminId;

            // Kiểm tra dữ liệu trạng thái
            if (!newStatus.HasValue || !ModelState.IsValid)
            {
                TempData["ErrorMessage"] =
                    "Trạng thái tài khoản không hợp lệ.";

                return RedirectToAction("Index",
                    new { tuKhoa, trangThai });
            }

            // Không được tự thay đổi trạng thái tài khoản
            if (id == currentId)
            {
                TempData["ErrorMessage"] =
                    "Bạn không thể tự khóa tài khoản đang đăng nhập.";

                return RedirectToAction("Index",
                    new { tuKhoa, trangThai });
            }

            try
            {
                using (var transaction = db.Database.BeginTransaction(
                    IsolationLevel.Serializable))
                {
                    // Kiểm tra lại quyền trong giao dịch
                    bool actorIsAdmin = db.users.Any(u =>
                        u.id == currentId &&
                        u.role == "admin" &&
                        u.status);

                    if (!actorIsAdmin)
                    {
                        return new HttpStatusCodeResult(
                            HttpStatusCode.Forbidden);
                    }

                    // Tìm tài khoản cần thay đổi
                    var user = db.users.FirstOrDefault(u =>
                        u.id == id &&
                        u.role == "admin");

                    if (user == null)
                    {
                        return HttpNotFound();
                    }

                    // Không cập nhật lại nếu trạng thái đã giống nhau
                    if (user.status == newStatus.Value)
                    {
                        transaction.Commit();

                        TempData["SuccessMessage"] =
                            "Tài khoản đã ở trạng thái được yêu cầu.";

                        return RedirectToAction("Index",
                            new { tuKhoa, trangThai });
                    }

                    // Không được khóa Admin hoạt động cuối cùng
                    if (!newStatus.Value)
                    {
                        int activeAdminCount = db.users.Count(u =>
                            u.role == "admin" && u.status);

                        if (activeAdminCount <= 1)
                        {
                            TempData["ErrorMessage"] =
                                "Không thể khóa tài khoản Admin đang hoạt động cuối cùng.";

                            return RedirectToAction("Index",
                                new { tuKhoa, trangThai });
                        }
                    }

                    // Cập nhật trạng thái tài khoản
                    user.status = newStatus.Value;
                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] = user.status
                        ? "Đã mở khóa tài khoản " + user.name + "."
                        : "Đã khóa tài khoản " + user.name + ".";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());

                TempData["ErrorMessage"] =
                    "Không thể thay đổi trạng thái tài khoản. Vui lòng thử lại.";
            }

            return RedirectToAction("Index",
                new { tuKhoa, trangThai });
        }

        // ==================== KIỂM TRA THÔNG TIN TÀI KHOẢN ====================
        private void ValidateAccountInfo(
            AdminAccountInfoViewModel model,
            int? existingId)
        {
            // Chỉ loại bỏ khoảng trắng thừa, không viết hoa họ tên
            model.Name = (model.Name ?? "").Trim();
            model.Email = (model.Email ?? "").Trim().ToLowerInvariant();
            model.Phone = (model.Phone ?? "").Trim();
            // Kiểm tra họ tên
            if (string.IsNullOrWhiteSpace(model.Name))
            {
                ModelState.AddModelError(
                    "Name",
                    "Họ tên không được để trống.");
            }
            else if (model.Name.Length > 100)
            {
                ModelState.AddModelError(
                    "Name",
                    "Họ tên không được vượt quá 100 ký tự.");
            }

            // Kiểm tra email
            if (string.IsNullOrWhiteSpace(model.Email))
            {
                ModelState.AddModelError(
                    "Email",
                    "Email không được để trống.");
            }
            else if (model.Email.Length > 150)
            {
                ModelState.AddModelError(
                    "Email",
                    "Email không được vượt quá 150 ký tự.");
            }
            else if (!new System.ComponentModel.DataAnnotations
                .EmailAddressAttribute().IsValid(model.Email))
            {
                ModelState.AddModelError(
                    "Email",
                    "Email không đúng định dạng.");
            }
            else
            {
                string email = model.Email;

                var query = db.users.Where(u =>
                    u.email != null &&
                    u.email.ToLower() == email);

                // Khi chỉnh sửa không kiểm tra trùng với chính tài khoản
                if (existingId.HasValue)
                {
                    query = query.Where(u =>
                        u.id != existingId.Value);
                }

                if (query.Any())
                {
                    ModelState.AddModelError(
                        "Email",
                        "Email này đã được sử dụng.");
                }
            }

            // Kiểm tra số điện thoại
            if (!string.IsNullOrWhiteSpace(model.Phone))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(
                    model.Phone, @"^0[0-9]{9}$"))
                {
                    ModelState.AddModelError(
                        "Phone",
                        "Số điện thoại phải gồm 10 chữ số và bắt đầu bằng số 0.");
                }
            }
        }

        // ==================== BĂM MẬT KHẨU SHA256 ====================
        private static string MaHoaMatKhau(string password)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] bytes = sha256.ComputeHash(
                    Encoding.UTF8.GetBytes(password));

                var builder = new StringBuilder();

                foreach (byte b in bytes)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        // ==================== GIẢI PHÓNG DATABASE ====================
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