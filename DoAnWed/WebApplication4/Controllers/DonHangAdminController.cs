using System;
using System.Collections.Generic;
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
        // ==================== DANH SÁCH TRẠNG THÁI ====================
        private static readonly string[] OrderStatuses =
        {
            "new",
            "processing",
            "shipping",
            "completed",
            "cancelled"
        };

        private static readonly string[] PaymentStatuses =
        {
            "unpaid",
            "paid",
            "cancelled"
        };

        private static readonly string[] PaymentMethods =
        {
            "COD",
            "BANK_QR",
            "CARD"
        };

        // ==================== DANH SÁCH ĐƠN HÀNG ====================
        [HttpGet]
        public ActionResult Index(
            string tuKhoa,
            string trangThai,
            string paymentStatus,
            string tuNgay,
            string denNgay,
            string paymentMethod = null)
        {
            tuKhoa = (tuKhoa ?? "").Trim();
            trangThai = (trangThai ?? "").Trim().ToLowerInvariant();
            paymentStatus = (paymentStatus ?? "").Trim().ToLowerInvariant();
            paymentMethod = (paymentMethod ?? "").Trim().ToUpperInvariant();
            tuNgay = (tuNgay ?? "").Trim();
            denNgay = (denNgay ?? "").Trim();

            // Giữ lại các giá trị bộ lọc
            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;
            ViewBag.PaymentStatus = paymentStatus;
            ViewBag.PaymentMethod = paymentMethod;
            ViewBag.TuNgay = tuNgay;
            ViewBag.DenNgay = denNgay;
            ViewBag.DateError = null;
            ViewBag.FilterError = null;

            // ==================== KIỂM TRA BỘ LỌC ====================
            if (!string.IsNullOrEmpty(trangThai) &&
                !OrderStatuses.Contains(trangThai))
            {
                ViewBag.FilterError = "Trạng thái đơn hàng không hợp lệ.";
                return View(new List<orders>());
            }

            if (!string.IsNullOrEmpty(paymentStatus) &&
                !PaymentStatuses.Contains(paymentStatus))
            {
                ViewBag.FilterError = "Trạng thái thanh toán không hợp lệ.";
                return View(new List<orders>());
            }

            if (!string.IsNullOrEmpty(paymentMethod) &&
                !PaymentMethods.Contains(paymentMethod))
            {
                ViewBag.FilterError = "Phương thức thanh toán không hợp lệ.";
                return View(new List<orders>());
            }

            // ==================== RÀNG BUỘC NGÀY ====================
            DateTime startDate = DateTime.MinValue;
            DateTime endDate = DateTime.MinValue;
            DateTime today = DateTime.Today;

            bool hasStartDate = !string.IsNullOrWhiteSpace(tuNgay);
            bool hasEndDate = !string.IsNullOrWhiteSpace(denNgay);

            bool validStart = !hasStartDate ||
                DateInputHelper.TryParseDate(tuNgay, out startDate);

            bool validEnd = !hasEndDate ||
                DateInputHelper.TryParseDate(denNgay, out endDate);

            string dateError = null;

            if (!validStart)
            {
                dateError = "Ngày bắt đầu không hợp lệ.";
            }
            else if (!validEnd)
            {
                dateError = "Ngày kết thúc không hợp lệ.";
            }
            else if (hasStartDate && startDate.Date > today)
            {
                dateError = "Ngày bắt đầu không được lớn hơn ngày hiện tại.";
            }
            else if (hasEndDate && endDate.Date > today)
            {
                dateError = "Ngày kết thúc không được lớn hơn ngày hiện tại.";
            }
            else if (hasStartDate && hasEndDate &&
                     startDate.Date > endDate.Date)
            {
                dateError = "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.";
            }

            // Chuẩn hóa ngày để hiển thị trên giao diện
            if (hasStartDate && validStart)
            {
                ViewBag.TuNgay = startDate.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            if (hasEndDate && validEnd)
            {
                ViewBag.DenNgay = endDate.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            // Không thực hiện lọc nếu ngày không hợp lệ
            if (!string.IsNullOrWhiteSpace(dateError))
            {
                ViewBag.DateError = dateError;
                return View(new List<orders>());
            }

            // ==================== LẤY DỮ LIỆU ĐƠN HÀNG ====================
            var query = db.orders
                .AsNoTracking()
                .Include(o => o.users)
                .Include(o => o.promotions)
                .AsQueryable();

            // ==================== TÌM KIẾM ====================
            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.ToLowerInvariant();
                string idKeyword = kw.TrimStart('#');

                if (idKeyword.StartsWith("dh"))
                {
                    idKeyword = idKeyword.Substring(2);
                }

                int parsedId;
                bool hasId = int.TryParse(idKeyword, out parsedId);

                query = query.Where(o =>
                    (hasId && o.id == parsedId) ||
                    (o.receiver_name != null &&
                     o.receiver_name.ToLower().Contains(kw)) ||
                    (o.phone != null &&
                     o.phone.Contains(kw)) ||
                    (o.delivery_address != null &&
                     o.delivery_address.ToLower().Contains(kw)) ||
                    (o.users != null &&
                        ((o.users.name != null &&
                          o.users.name.ToLower().Contains(kw)) ||
                         (o.users.phone != null &&
                          o.users.phone.Contains(kw)) ||
                         (o.users.email != null &&
                          o.users.email.ToLower().Contains(kw))))
                );
            }

            // ==================== LỌC TRẠNG THÁI ĐƠN ====================
            if (!string.IsNullOrWhiteSpace(trangThai))
            {
                query = query.Where(o =>
                    o.status != null &&
                    o.status.ToLower() == trangThai);
            }

            // ==================== LỌC TRẠNG THÁI THANH TOÁN ====================
            if (!string.IsNullOrWhiteSpace(paymentStatus))
            {
                query = query.Where(o =>
                    (o.payment_status.Trim().ToLower() == "unpaid" && o.payment_method.Trim().ToUpper() == "BANK_QR" &&
                     o.status.Trim().ToLower() != "cancelled" && o.status.Trim().ToLower() != "canceled"
                        ? "paid" : o.payment_status.Trim().ToLower()) == paymentStatus);
            }

            // ==================== LỌC PHƯƠNG THỨC THANH TOÁN ====================
            if (!string.IsNullOrWhiteSpace(paymentMethod))
            {
                query = query.Where(o =>
                    o.payment_method != null &&
                    o.payment_method.ToUpper() == paymentMethod);
            }

            // ==================== LỌC TỪ NGÀY ====================
            if (hasStartDate)
            {
                DateTime start = startDate.Date;
                query = query.Where(o => o.created_at >= start);
            }

            // ==================== LỌC ĐẾN HẾT NGÀY ====================
            if (hasEndDate)
            {
                DateTime endExclusive = endDate.Date.AddDays(1);
                query = query.Where(o => o.created_at < endExclusive);
            }

            // Đơn hàng mới nhất hiển thị trước
            var dsDonHang = query
                .OrderByDescending(o => o.created_at)
                .ThenByDescending(o => o.id)
                .ToList();

            return View(dsDonHang);
        }

        // ==================== CHI TIẾT ĐƠN HÀNG ====================
        [HttpGet]
        public ActionResult Details(int? id)
        {
            if (!id.HasValue)
            {
                return new HttpStatusCodeResult(
                    HttpStatusCode.BadRequest);
            }

            var order = db.orders
                .Include(o => o.users)
                .Include(o => o.promotions)
                .Include(o => o.order_items.Select(
                    oi => oi.order_item_toppings))
                .Include(o => o.order_items.Select(
                    oi => oi.products))
                .Include(o => o.order_status_histories.Select(
                    h => h.users))
                .FirstOrDefault(o => o.id == id.Value);

            if (order == null)
            {
                return HttpNotFound();
            }

            return View(order);
        }

        // ==================== ĐƯỜNG DẪN CHI TIẾT PHỤ ====================
        [HttpGet]
        public ActionResult ChiTiet(int? id)
        {
            return RedirectToAction("Details", new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateStatus(int id, string newStatus, string note)
        {
            const int NoteMaxLength = 255;
            string trimmedNote = (note ?? "").Trim();
            string target = (newStatus ?? "").Trim().ToLowerInvariant();

            if (trimmedNote.Length > NoteMaxLength)
            {
                TempData["ErrorMessage"] = "Ghi chú không được vượt quá 255 ký tự.";
                return RedirectToAction("Details", new { id });
            }

            if (!OrderStatuses.Contains(target))
            {
                TempData["ErrorMessage"] = "Trạng thái đơn hàng không hợp lệ.";
                return RedirectToAction("Details", new { id });
            }

            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    var order = OrderPaymentHelper.LockOrder(db, id);
                    if (order == null) return HttpNotFound();

                    string current = (order.status ?? "").Trim().ToLowerInvariant();
                    if (!IsValidOrderTransition(current, target))
                    {
                        TempData["ErrorMessage"] = $"Không thể chuyển đơn hàng từ " +
                            $"'{GetStatusDisplayName(current)}' sang '{GetStatusDisplayName(target)}'.";
                        return RedirectToAction("Details", new { id });
                    }

                    int officerId = GetOfficerUserId();
                    bool paidCancellation = target == "cancelled" && OrderPaymentHelper.HasPaymentConfirmation(order);
                    string historyNote = string.IsNullOrWhiteSpace(trimmedNote)
                        ? $"Quản trị viên cập nhật trạng thái sang '{GetStatusDisplayName(target)}'"
                        : trimmedNote;

                    const string refundNote = " [Đơn đã thanh toán, cần kiểm tra hoàn tiền]";
                    if (paidCancellation && historyNote.Length + refundNote.Length <= NoteMaxLength)
                        historyNote += refundNote;

                    db.order_status_histories.Add(new order_status_histories
                    {
                        order_id = order.id,
                        old_status = order.status,
                        new_status = target,
                        changed_by = officerId,
                        changed_at = DateTime.Now,
                        note = historyNote
                    });
                    order.status = target;
                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] =
                        $"Đã cập nhật đơn hàng #{order.id} sang trạng thái '{GetStatusDisplayName(target)}' thành công!";
                    if (paidCancellation)
                        TempData["SuccessMessage"] += " Đơn đã thanh toán, cần xử lý hoàn tiền riêng.";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                TempData["ErrorMessage"] = "Không thể cập nhật trạng thái đơn hàng. " +
                    "Vui lòng kiểm tra lại dữ liệu và ràng buộc trong Database.";
            }

            return RedirectToAction("Details", new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmPayment(int id, string note = null)
        {
            string trimmedNote = (note ?? "").Trim();
            if (trimmedNote.Length > 255)
            {
                TempData["ErrorMessage"] = "Ghi chú không được vượt quá 255 ký tự.";
                return RedirectToAction("Details", new { id });
            }

            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    var order = OrderPaymentHelper.LockOrder(db, id);
                    if (order == null) return HttpNotFound();

                    db.Entry(order).Collection(o => o.order_status_histories).Load();
                    if (!OrderPaymentHelper.CanConfirmPayment(order))
                    {
                        TempData["ErrorMessage"] = OrderPaymentHelper.HasPaymentConfirmation(order)
                            ? "Cửa hàng đã xác nhận nhận tiền cho đơn này."
                            : OrderPaymentHelper.IsCashOnDelivery(order) && OrderPaymentHelper.PaymentStatus(order) == "unpaid" &&
                              !string.Equals(order.status, "cancelled", StringComparison.OrdinalIgnoreCase)
                                ? "Khách cần xác nhận đã nhận món trước khi cửa hàng xác nhận tiền COD."
                                : "Đơn hàng này không thể xác nhận thanh toán.";
                        return RedirectToAction("Details", new { id });
                    }

                    int officerId = GetOfficerUserId();
                    order.payment_status = "paid";
                    db.order_status_histories.Add(new order_status_histories
                    {
                        order_id = order.id,
                        old_status = order.status,
                        new_status = order.status,
                        changed_by = officerId,
                        changed_at = DateTime.Now,
                        note = string.IsNullOrWhiteSpace(trimmedNote)
                            ? "Quản trị viên xác nhận đã nhận tiền thanh toán."
                            : trimmedNote
                    });
                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] = $"Đã xác nhận nhận tiền cho đơn hàng #{order.id}.";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                TempData["ErrorMessage"] = "Không thể xác nhận thanh toán. Vui lòng thử lại.";
            }

            return RedirectToAction("Details", new { id });
        }

        // ==================== RÀNG BUỘC CHUYỂN TRẠNG THÁI ====================
        private static bool IsValidOrderTransition(
            string current,
            string target)
        {
            current = (current ?? "").Trim().ToLowerInvariant();
            target = (target ?? "").Trim().ToLowerInvariant();

            switch (current)
            {
                // Chờ xác nhận
                case "new":
                    return target == "processing" ||
                           target == "cancelled";

                // Đang chuẩn bị
                case "processing":
                    return target == "shipping" ||
                           target == "cancelled";

                // Đang giao
                case "shipping":
                    return target == "completed" ||
                           target == "cancelled";

                // Trạng thái kết thúc
                case "completed":
                case "cancelled":
                    return false;

                default:
                    return false;
            }
        }

        // ==================== LẤY ID QUẢN TRỊ VIÊN ====================
        private int GetOfficerUserId()
        {
            int? currentId = CartService.GetCurrentUserId(Session);

            if (!currentId.HasValue &&
                Session != null &&
                Session["UserId"] != null)
            {
                int sessionUserId;

                if (int.TryParse(
                    Session["UserId"].ToString(),
                    out sessionUserId))
                {
                    currentId = sessionUserId;
                }
            }

            if (currentId.HasValue)
            {
                var officer = db.users.Find(currentId.Value);

                if (officer != null &&
                    officer.status &&
                    string.Equals(
                        officer.role,
                        "admin",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return officer.id;
                }
            }

            // Không ghi lịch sử bằng ID khách hàng hoặc Admin khác
            throw new InvalidOperationException(
                "Không xác định được quản trị viên đang thao tác.");
        }

        // ==================== TÊN TRẠNG THÁI TIẾNG VIỆT ====================
        private static string GetStatusDisplayName(string status)
        {
            switch ((status ?? "").Trim().ToLowerInvariant())
            {
                case "new":
                    return "Chờ xác nhận";
                case "processing":
                    return "Đang chuẩn bị";
                case "shipping":
                    return "Đang giao";
                case "completed":
                    return "Đã giao";
                case "cancelled":
                    return "Đã hủy";
                default:
                    return "Không xác định";
            }
        }
    }
}
