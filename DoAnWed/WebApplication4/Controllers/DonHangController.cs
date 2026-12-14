using System;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Helpers;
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

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult CancelOrder(int id, string trangThai = null)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return RedirectToAction("DangNhap", "NguoiDung", new
                {
                    returnUrl = Url.Action("LichSuDonHang", new { trangThai })
                });
            }

            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    var order = OrderPaymentHelper.LockOrder(db, id);
                    if (order == null || order.user_id != userId.Value) return HttpNotFound();

                    if (!OrderPaymentHelper.CanCustomerCancel(order))
                    {
                        TempData["CancelError"] = OrderPaymentHelper.IsCancelled(order)
                            ? $"Đơn hàng #DH{id} đã được hủy."
                            : "Bạn chỉ có thể hủy đơn khi đơn còn ở trạng thái Chờ xác nhận.";
                        return RedirectToAction("LichSuDonHang", new { trangThai });
                    }

                    bool isPaid = OrderPaymentHelper.HasPaymentConfirmation(order);
                    db.order_status_histories.Add(new order_status_histories
                    {
                        order_id = order.id,
                        old_status = order.status,
                        new_status = "cancelled",
                        changed_by = userId.Value,
                        changed_at = DateTime.Now,
                        note = isPaid
                            ? "Khách hàng hủy đơn. Đơn đã thanh toán, cần kiểm tra hoàn tiền."
                            : "Khách hàng hủy đơn trước khi cửa hàng chuẩn bị món."
                    });
                    order.status = "cancelled";
                    db.SaveChanges();
                    transaction.Commit();

                    TempData["CancelSuccess"] = $"Đã hủy đơn hàng #DH{id}." +
                        (isPaid ? " Vui lòng liên hệ cửa hàng để kiểm tra việc hoàn tiền." : "");
                    if (string.Equals(trangThai?.Trim(), "new", StringComparison.OrdinalIgnoreCase))
                    {
                        trangThai = "cancelled";
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                TempData["CancelError"] = "Chưa thể hủy đơn hàng. Vui lòng thử lại.";
            }

            return RedirectToAction("LichSuDonHang", new { trangThai });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ConfirmReceipt(int id, bool fromHistory = false, string trangThai = null)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("ChiTiet", new { id }) });
            }

            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    var order = OrderPaymentHelper.LockOrder(db, id);
                    if (order == null || order.user_id != userId.Value) return HttpNotFound();

                    if (!OrderPaymentHelper.IsDelivered(order))
                    {
                        TempData["ReceiptError"] = "Bạn chỉ có thể xác nhận nhận món khi đơn đã giao.";
                    }
                    else
                    {
                        db.Entry(order).Collection(o => o.order_status_histories).Load();
                        if (!OrderPaymentHelper.HasCustomerReceipt(order))
                        {
                            db.order_status_histories.Add(new order_status_histories
                            {
                                order_id = order.id,
                                old_status = "completed",
                                new_status = "completed",
                                changed_by = userId.Value,
                                changed_at = DateTime.Now,
                                note = OrderPaymentHelper.ReceiptNote
                            });
                            db.SaveChanges();
                        }
                        transaction.Commit();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                TempData["ReceiptError"] = "Chưa thể xác nhận đã nhận món. Vui lòng thử lại.";
            }

            return fromHistory
                ? RedirectToAction("LichSuDonHang", new { trangThai })
                : RedirectToAction("Success", "ThanhToan", new { id });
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
