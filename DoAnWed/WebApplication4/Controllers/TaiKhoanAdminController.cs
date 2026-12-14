using System;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public class TaiKhoanAdminController : AdminBaseController
    {
        // GET: /TaiKhoanAdmin
        public ActionResult Index(string tuKhoa, string trangThai)
        {
            // Chỉ truy vấn danh sách tài khoản khách hàng (customer), không bao giờ hiển thị hoặc quản lý tài khoản admin ở đây
            var query = db.users
                .Where(u => u.role == "customer")
                .Include(u => u.orders)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.Trim().ToLowerInvariant();
                int id;
                bool hasId = int.TryParse(kw.TrimStart('#'), out id);
                // Tìm theo tên vai trò hiển thị trong phạm vi khách hàng được phép quản lý.
                bool matchesRoleLabel = "khách hàng".Contains(kw) || "khach hang".Contains(kw);
                query = query.Where(u => (hasId && u.id == id) || u.name.ToLower().Contains(kw) ||
                                         u.email.ToLower().Contains(kw) || (u.phone != null && u.phone.Contains(kw)) ||
                                         u.role.ToLower().Contains(kw) || matchesRoleLabel);
            }

            if (trangThai == "hoat-dong")
            {
                query = query.Where(u => u.status);
            }
            else if (trangThai == "bi-khoa")
            {
                query = query.Where(u => !u.status);
            }

            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;

            var dsKhachHang = query.OrderByDescending(u => u.created_at).ToList();
            return View(dsKhachHang);
        }

        // POST: /TaiKhoanAdmin/ToggleStatus
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var user = db.users.Find(id);
            if (user == null)
            {
                return HttpNotFound();
            }

            // Bảo vệ an toàn: Chỉ cho phép bật/tắt tài khoản khách hàng, tuyệt đối không thay đổi vai trò hoặc thao tác trên admin
            if (!string.Equals(user.role, "customer", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "Chỉ được phép bật hoặc tắt trạng thái của tài khoản khách hàng.";
                return RedirectToAction("Index");
            }

            user.status = !user.status;
            // Không bao giờ chạm đến mật khẩu đã mã hóa (password_hash) hoặc quyền hạn (role)
            db.SaveChanges();

            TempData["SuccessMessage"] = user.status
                ? $"Đã kích hoạt lại tài khoản \"{user.name}\" thành công!"
                : $"Đã khóa tài khoản khách hàng \"{user.name}\" thành công!";

            return RedirectToAction("Index");
        }
    }
}
