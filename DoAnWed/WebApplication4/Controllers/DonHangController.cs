using System;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class DonHangController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();

        // GET: /DonHang/LichSuDonHang
        public ActionResult LichSuDonHang(string trangThai = null)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập tài khoản để xem lịch sử đơn hàng.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("LichSuDonHang", "DonHang") });
            }

            // Chỉ truy vấn đúng đơn hàng của chính tài khoản đang đăng nhập
            var query = db.orders
                .Include(o => o.promotions)
                .Include(o => o.order_items.Select(oi => oi.order_item_toppings))
                .Include(o => o.order_status_histories)
                .Where(o => o.user_id == userId.Value);

            if (!string.IsNullOrWhiteSpace(trangThai))
            {
                string st = trangThai.Trim().ToLowerInvariant();
                query = query.Where(o => o.status.ToLower() == st);
            }

            ViewBag.TrangThai = trangThai;

            var dsDonHang = query.OrderByDescending(o => o.created_at).ToList();
            return View(dsDonHang);
        }

        // GET: /DonHang/ChiTiet/5
        public ActionResult ChiTiet(int? id)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập để xem chi tiết đơn hàng.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("ChiTiet", "DonHang", new { id }) });
            }

            if (!id.HasValue)
            {
                return RedirectToAction("LichSuDonHang");
            }

            // Kiểm tra chỉ cho phép xem đơn hàng của chính mình (hoặc admin)
            var order = db.orders.FirstOrDefault(o => o.id == id.Value);
            if (order == null)
            {
                return HttpNotFound();
            }

            if (order.user_id != userId.Value && !CartService.IsAdmin(Session))
            {
                return new HttpStatusCodeResult(HttpStatusCode.Forbidden);
            }

            // Chuyển hướng tới trang biên lai chính thức và vòng quay thưởng
            return RedirectToAction("Success", "ThanhToan", new { id = id.Value });
        }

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
