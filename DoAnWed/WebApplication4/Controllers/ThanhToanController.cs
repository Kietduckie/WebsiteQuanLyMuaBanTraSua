using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class ThanhToanController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();
        private const decimal DEFAULT_SHIPPING_FEE = 15000m;

        private static readonly HashSet<string> AllowedPaymentMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "COD", "BANK_QR", "CARD"
        };

        // GET: /ThanhToan/Checkout
        [HttpGet]
        public ActionResult Checkout()
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập tài khoản trước khi xác nhận thanh toán.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("Checkout", "ThanhToan") });
            }

            var userCart = CartService.GetUserCart(db, Session);
            if (userCart == null)
            {
                return RedirectToAction("Index", "GioHang");
            }

            var cartItems = CartService.BuildCartViewModels(db, userCart.id);
            if (!cartItems.Any())
            {
                return RedirectToAction("Index", "GioHang");
            }

            var model = new ThanhToan
            {
                CartItems = cartItems,
                Subtotal = cartItems.Sum(x => x.LineTotal),
                ShippingFee = DEFAULT_SHIPPING_FEE,
                PaymentMethod = "COD"
            };

            var user = db.users.Find(userId.Value);
            if (user != null)
            {
                model.ReceiverName = user.name;
                model.Phone = user.phone;
            }

            var lastOrderWithAddress = db.orders
                .Where(o => o.user_id == userId.Value && !string.IsNullOrEmpty(o.delivery_address))
                .OrderByDescending(o => o.created_at)
                .FirstOrDefault();
            if (lastOrderWithAddress != null)
            {
                model.DeliveryAddress = lastOrderWithAddress.delivery_address;
            }

            string savedVoucher = Session["CartVoucher"] as string ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(savedVoucher))
            {
                var preview = PromotionService.PreviewPromotion(db, savedVoucher, model.Subtotal);
                if (preview.IsValid)
                {
                    model.AppliedVoucherCode = preview.Code;
                    model.VoucherType = "ITEM";
                    model.ItemDiscount = preview.DiscountAmount;
                }
                else
                {
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");
                    ViewBag.VoucherWarning = preview.Message;
                }
            }

            ViewBag.AvailablePromotions = CartService.GetActivePromotions(db);
            return View(model);
        }

        // POST: /ThanhToan/Checkout
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Checkout(ThanhToan form)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập tài khoản trước khi xác nhận đặt hàng.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("Checkout", "ThanhToan") });
            }

            var userCart = CartService.GetUserCart(db, Session);
            if (userCart == null)
            {
                return RedirectToAction("Index", "GioHang");
            }

            var cartItems = CartService.BuildCartViewModels(db, userCart.id);
            if (!cartItems.Any())
            {
                return RedirectToAction("Index", "GioHang");
            }

            form.CartItems = cartItems;
            form.Subtotal = cartItems.Sum(x => x.LineTotal);
            form.ShippingFee = DEFAULT_SHIPPING_FEE;
            ViewBag.AvailablePromotions = CartService.GetActivePromotions(db);

            string paymentMethod = (form.PaymentMethod ?? "COD").Trim().ToUpperInvariant();
            if (!AllowedPaymentMethods.Contains(paymentMethod))
            {
                ModelState.AddModelError("PaymentMethod", "Phương thức thanh toán không hợp lệ.");
            }
            form.PaymentMethod = paymentMethod;

            string voucherCode = !string.IsNullOrWhiteSpace(form.AppliedVoucherCode)
                ? form.AppliedVoucherCode
                : (Session["CartVoucher"] as string ?? string.Empty);

            if (!ModelState.IsValid)
            {
                if (!string.IsNullOrWhiteSpace(voucherCode))
                {
                    var preview = PromotionService.PreviewPromotion(db, voucherCode, form.Subtotal);
                    if (preview.IsValid)
                    {
                        form.AppliedVoucherCode = preview.Code;
                        form.VoucherType = "ITEM";
                        form.ItemDiscount = preview.DiscountAmount;
                    }
                }
                return View(form);
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    int? promotionId = null;
                    decimal discountAmount = 0m;

                    if (!string.IsNullOrWhiteSpace(voucherCode))
                    {
                        var promoResult = PromotionService.ApplyPromotionInTransaction(db, voucherCode, form.Subtotal);
                        if (!promoResult.IsValid)
                        {
                            transaction.Rollback();
                            Session.Remove("CartVoucher");
                            Session.Remove("CartVoucherType");
                            Session.Remove("CartVoucherDiscount");
                            form.AppliedVoucherCode = string.Empty;
                            form.VoucherType = string.Empty;
                            form.ItemDiscount = 0m;
                            ModelState.AddModelError(string.Empty, promoResult.Message);
                            return View(form);
                        }

                        promotionId = promoResult.PromotionId;
                        discountAmount = promoResult.DiscountAmount;
                    }

                    decimal finalTotal = Math.Max(0m, form.Subtotal - discountAmount) + form.ShippingFee;

                    // 1. Lưu bảng orders
                    // Chưa có cổng thanh toán xác nhận thực tế nên mọi đơn mới (kể cả COD) đều ở trạng thái unpaid
                    var order = new orders
                    {
                        user_id = userId.Value,
                        promotion_id = promotionId,
                        receiver_name = form.ReceiverName.Trim(),
                        phone = form.Phone.Trim(),
                        delivery_address = form.DeliveryAddress.Trim(),
                        subtotal = form.Subtotal,
                        discount_amount = discountAmount,
                        total = finalTotal,
                        payment_method = paymentMethod,
                        payment_status = "unpaid",
                        status = "new",
                        created_at = DateTime.Now
                    };
                    db.orders.Add(order);
                    db.SaveChanges();

                    // 2. Lưu bảng order_items & order_item_toppings (snapshot tên & giá tại thời điểm mua)
                    var dbCartItems = db.cart_items.Where(ci => ci.cart_id == userCart.id).ToList();
                    foreach (var ci in dbCartItems)
                    {
                        var prod = db.products.Find(ci.product_id);
                        var size = db.product_sizes.Find(ci.product_size_id);

                        decimal unitPrice = (prod != null ? prod.price : 0m) + (size != null ? size.extra_price : 0m);

                        var ciToppings = (from cit in db.cart_item_toppings
                                          where cit.cart_item_id == ci.id
                                          join t in db.toppings on cit.topping_id equals t.id
                                          select new { cit, t }).ToList();

                        decimal toppingPerCup = ciToppings.Sum(x => x.t.price * x.cit.quantity);
                        decimal lineTotal = (unitPrice + toppingPerCup) * ci.quantity;

                        string itemNote = ci.note;
                        if (!string.IsNullOrWhiteSpace(form.OrderNote))
                        {
                            string orderNoteClean = form.OrderNote.Trim();
                            itemNote = string.IsNullOrWhiteSpace(itemNote)
                                ? $"[Ghi chú đơn: {orderNoteClean}]"
                                : $"{itemNote} | [Ghi chú đơn: {orderNoteClean}]";
                        }

                        if (!string.IsNullOrEmpty(itemNote) && itemNote.Length > 255)
                        {
                            itemNote = itemNote.Substring(0, 255);
                        }

                        var orderItem = new order_items
                        {
                            order_id = order.id,
                            product_id = ci.product_id,
                            product_size_id = ci.product_size_id,
                            product_name_snapshot = prod != null ? prod.name : "Sản phẩm",
                            size_name_snapshot = size != null ? size.size_name : "M",
                            quantity = ci.quantity,
                            unit_price = unitPrice,
                            sugar_level = ci.sugar_level,
                            ice_level = ci.ice_level,
                            note = itemNote,
                            line_total = lineTotal
                        };
                        db.order_items.Add(orderItem);
                        db.SaveChanges();

                        foreach (var top in ciToppings)
                        {
                            db.order_item_toppings.Add(new order_item_toppings
                            {
                                order_item_id = orderItem.id,
                                topping_id = top.t.id,
                                topping_name_snapshot = top.t.name,
                                unit_price = top.t.price,
                                quantity = top.cit.quantity
                            });
                        }
                    }

                    // 3. Lưu lịch sử trạng thái đơn hàng
                    db.order_status_histories.Add(new order_status_histories
                    {
                        order_id = order.id,
                        old_status = null,
                        new_status = "new",
                        changed_by = userId.Value,
                        changed_at = DateTime.Now,
                        note = string.IsNullOrWhiteSpace(form.OrderNote)
                            ? "Khách tạo đơn hàng"
                            : $"Khách tạo đơn - Ghi chú: {form.OrderNote.Trim()}"
                    });

                    // 4. Xóa giỏ hàng sau khi đặt thành công
                    var cartItemIds = dbCartItems.Select(x => x.id).ToList();
                    if (cartItemIds.Any())
                    {
                        db.cart_item_toppings.RemoveRange(db.cart_item_toppings.Where(t => cartItemIds.Contains(t.cart_item_id)));
                        db.cart_items.RemoveRange(dbCartItems);
                    }

                    db.SaveChanges();
                    transaction.Commit();

                    Session.Remove("GioHang");
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");

                    return RedirectToAction("Success", new { id = order.id });
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    ModelState.AddModelError(string.Empty, "Không thể tạo đơn hàng: " + ex.Message);
                    return View(form);
                }
            }
        }

        // POST: /ThanhToan/ApplyCheckoutVoucherAjax
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ApplyCheckoutVoucherAjax(string code)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return Json(new { success = false, message = "Vui lòng đăng nhập để áp dụng mã khuyến mãi." });
            }

            var userCart = CartService.GetUserCart(db, Session);
            var cartItems = userCart != null ? CartService.BuildCartViewModels(db, userCart.id) : new List<GioHang>();
            decimal subtotal = cartItems.Sum(x => x.LineTotal);

            var tempModel = new ThanhToan
            {
                Subtotal = subtotal,
                ShippingFee = DEFAULT_SHIPPING_FEE
            };

            string cleanCode = PromotionService.NormalizeCode(code);
            if (string.IsNullOrEmpty(cleanCode))
            {
                Session.Remove("CartVoucher");
                Session.Remove("CartVoucherType");
                Session.Remove("CartVoucherDiscount");
                return Json(new
                {
                    success = true,
                    code = string.Empty,
                    voucherType = string.Empty,
                    discount = 0m,
                    shippingFee = tempModel.ShippingFee,
                    finalTotal = tempModel.FinalTotal
                });
            }

            var preview = PromotionService.PreviewPromotion(db, cleanCode, subtotal);
            if (!preview.IsValid)
            {
                return Json(new
                {
                    success = false,
                    message = preview.Message
                });
            }

            tempModel.AppliedVoucherCode = preview.Code;
            tempModel.VoucherType = "ITEM";
            tempModel.ItemDiscount = preview.DiscountAmount;

            Session["CartVoucher"] = preview.Code;
            Session["CartVoucherType"] = "ITEM";
            Session["CartVoucherDiscount"] = preview.DiscountAmount;

            return Json(new
            {
                success = true,
                code = preview.Code,
                voucherType = "ITEM",
                discount = tempModel.TotalDiscount,
                shippingFee = tempModel.ShippingFee,
                finalTotal = tempModel.FinalTotal,
                message = preview.Message
            });
        }

        // GET: /ThanhToan/Success/5
        [HttpGet]
        public ActionResult Success(int? id)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập để xem thông tin đơn hàng.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("Success", "ThanhToan", new { id }) });
            }

            if (!id.HasValue)
            {
                return HttpNotFound();
            }

            var order = db.orders
                .Include(o => o.promotions)
                .Include(o => o.order_items.Select(oi => oi.order_item_toppings))
                .FirstOrDefault(o => o.id == id.Value);

            if (order == null)
            {
                return HttpNotFound();
            }

            if (order.user_id != userId.Value && !CartService.IsAdmin(Session))
            {
                return new HttpStatusCodeResult(HttpStatusCode.Forbidden);
            }

            return View(order);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
