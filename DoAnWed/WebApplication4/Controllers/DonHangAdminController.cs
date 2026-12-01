using System;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class DonHangAdminController : AdminBaseController
    {
        // GET: /DonHangAdmin
        public ActionResult Index(string tuKhoa, string trangThai, string paymentStatus, string tuNgay, string denNgay)
        {
            var query = db.orders
                .Include(o => o.users)
                .Include(o => o.promotions)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.Trim();
                int parsedId;
                if (int.TryParse(kw, out parsedId))
                {
                    query = query.Where(o => o.id == parsedId || o.receiver_name.Contains(kw) || o.phone.Contains(kw) || o.delivery_address.Contains(kw));
                }
                else
                {
                    query = query.Where(o => o.receiver_name.Contains(kw) || o.phone.Contains(kw) || o.delivery_address.Contains(kw));
                }
            }

            if (!string.IsNullOrWhiteSpace(trangThai))
            {
                string st = trangThai.Trim().ToLowerInvariant();
                query = query.Where(o => o.status.ToLower() == st);
            }

            if (!string.IsNullOrWhiteSpace(paymentStatus))
            {
                string ps = paymentStatus.Trim().ToLowerInvariant();
                query = query.Where(o => o.payment_status.ToLower() == ps);
            }

            if (!string.IsNullOrWhiteSpace(tuNgay) && DateInputHelper.TryParseDate(tuNgay, out DateTime startDate))
            {
                DateTime start = startDate.Date;
                query = query.Where(o => o.created_at >= start);
            }

            if (!string.IsNullOrWhiteSpace(denNgay) && DateInputHelper.TryParseDate(denNgay, out DateTime endDate))
            {
                DateTime endExclusive = endDate.Date.AddDays(1);
                query = query.Where(o => o.created_at < endExclusive);
            }

            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;
            ViewBag.PaymentStatus = paymentStatus;
            ViewBag.TuNgay = tuNgay;
            ViewBag.DenNgay = denNgay;

            var dsDonHang = query.OrderByDescending(o => o.created_at).ToList();
            return View(dsDonHang);
        }

        // GET: /DonHangAdmin/Details/5
        public ActionResult Details(int? id)
        {
            if (!id.HasValue)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            var order = db.orders
                .Include(o => o.users)
                .Include(o => o.promotions)
                .Include(o => o.order_items.Select(oi => oi.order_item_toppings))
                .Include(o => o.order_status_histories.Select(h => h.users))
                .FirstOrDefault(o => o.id == id.Value);

            if (order == null)
            {
                return HttpNotFound();
            }

            return View(order);
        }

        // GET: /DonHangAdmin/ChiTiet/5 (Alias)
        public ActionResult ChiTiet(int? id)
        {
            return RedirectToAction("Details", new { id });
        }

        // POST: /DonHangAdmin/UpdateStatus
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateStatus(int id, string newStatus, string note, bool confirmPayment = false)
        {
            const int NoteMaxLength = 255;

            var order = db.orders.Find(id);
            if (order == null)
            {
                return HttpNotFound();
            }

            // Validate note length before any mutation
            string trimmedNote = (note ?? "").Trim();
            if (trimmedNote.Length > NoteMaxLength)
            {
                TempData["ErrorMessage"] = $"Ghi chú quá dài ({trimmedNote.Length} ký tự). Vui lòng rút ngắn xuống tối đa {NoteMaxLength} ký tự.";
                return RedirectToAction("Details", new { id });
            }

            string current = (order.status ?? "").Trim().ToLowerInvariant();
            string target = (newStatus ?? "").Trim().ToLowerInvariant();

            bool isValidTransition = false;

            if (current == "new")
            {
                if (target == "processing" || target == "cancelled")
                {
                    isValidTransition = true;
                }
            }
            else if (current == "processing")
            {
                if (target == "completed" || target == "cancelled")
                {
                    isValidTransition = true;
                }
            }

            if (!isValidTransition)
            {
                TempData["ErrorMessage"] = $"Chuyển đổi trạng thái từ '{GetStatusDisplayName(current)}' sang '{GetStatusDisplayName(target)}' không hợp lệ. Đơn hàng 'Mới' chỉ có thể chuyển sang 'Đang xử lý' hoặc 'Đã hủy'. Đơn hàng 'Đang xử lý' chỉ có thể chuyển sang 'Hoàn thành' hoặc 'Đã hủy'.";
                return RedirectToAction("Details", new { id });
            }

            int officerId = GetOfficerUserId(order.user_id);
            string oldStatus = order.status;

            // Build historyNote: use user note when provided; otherwise generate a default
            string historyNote = string.IsNullOrWhiteSpace(trimmedNote)
                ? $"Quản trị viên cập nhật trạng thái sang '{GetStatusDisplayName(target)}'"
                : trimmedNote;

            // Completing with confirmPayment: append suffix only when it still fits the column
            if (target == "completed" && confirmPayment)
            {
                order.payment_status = "paid";
                // payment_status column records the change; suffix is informational only
                const string suffix = " [Xác nhận đã nhận đủ tiền thanh toán]";
                if (historyNote.Length + suffix.Length <= NoteMaxLength)
                {
                    historyNote += suffix;
                }
                // else omit suffix — the payment_status column already records the change
            }

            order.status = target;

            db.order_status_histories.Add(new order_status_histories
            {
                order_id = order.id,
                old_status = oldStatus,
                new_status = target,
                changed_by = officerId,
                changed_at = DateTime.Now,
                note = historyNote
            });

            db.SaveChanges();

            TempData["SuccessMessage"] = $"Đã cập nhật trạng thái đơn hàng #{order.id} sang '{GetStatusDisplayName(target)}' thành công!";
            return RedirectToAction("Details", new { id });
        }

        // POST: /DonHangAdmin/ConfirmPayment
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmPayment(int id, string note = null)
        {
            const int NoteMaxLength = 255;

            var order = db.orders.Find(id);
            if (order == null)
            {
                return HttpNotFound();
            }

            // Validate note length before any mutation
            string trimmedNote = (note ?? "").Trim();
            if (trimmedNote.Length > NoteMaxLength)
            {
                TempData["ErrorMessage"] = $"Ghi chú quá dài ({trimmedNote.Length} ký tự). Vui lòng rút ngắn xuống tối đa {NoteMaxLength} ký tự.";
                return RedirectToAction("Details", new { id });
            }

            if (string.Equals(order.payment_status, "paid", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = $"Đơn hàng #{order.id} đã được ghi nhận thanh toán trước đó.";
                return RedirectToAction("Details", new { id });
            }

            if (string.Equals(order.status, "cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(order.payment_status, "cancelled", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = $"Không thể xác nhận thanh toán cho đơn hàng đã bị hủy (#{order.id}).";
                return RedirectToAction("Details", new { id });
            }

            int officerId = GetOfficerUserId(order.user_id);
            order.payment_status = "paid";

            string historyNote = string.IsNullOrWhiteSpace(trimmedNote)
                ? "Quản trị viên xác nhận đã nhận thanh toán đơn hàng"
                : trimmedNote;

            db.order_status_histories.Add(new order_status_histories
            {
                order_id = order.id,
                old_status = order.status,
                new_status = order.status,
                changed_by = officerId,
                changed_at = DateTime.Now,
                note = historyNote
            });

            db.SaveChanges();

            TempData["SuccessMessage"] = $"Đã xác nhận thanh toán thành công cho đơn hàng #{order.id}!";
            return RedirectToAction("Details", new { id });
        }

        private int GetOfficerUserId(int fallbackUserId)
        {
            int? currentId = CartService.GetCurrentUserId(Session);
            if (!currentId.HasValue && Session != null && Session["UserId"] is int uid)
            {
                currentId = uid;
            }

            if (currentId.HasValue)
            {
                var officer = db.users.Find(currentId.Value);
                if (officer != null)
                {
                    return officer.id;
                }
            }

            var adminUser = db.users.FirstOrDefault(u => u.role == "admin");
            return adminUser != null ? adminUser.id : fallbackUserId;
        }

        private static string GetStatusDisplayName(string status)
        {
            switch ((status ?? "").ToLowerInvariant())
            {
                case "new": return "Đơn mới";
                case "processing": return "Đang xử lý";
                case "completed": return "Hoàn thành";
                case "cancelled": return "Đã hủy";
                default: return status;
            }
        }
    }
}
