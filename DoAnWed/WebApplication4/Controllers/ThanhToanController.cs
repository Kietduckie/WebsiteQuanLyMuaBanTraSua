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
                var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, null, savedVoucher, model.Subtotal);
                if (preview.IsValid)
                {
                    model.AppliedVoucherCode = preview.Code;
                    model.VoucherType = "ITEM";
                    model.ItemDiscount = preview.DiscountAmount;
                }
                else
                {
                    ClearVoucherSession();
                    ViewBag.VoucherWarning = preview.Message;
                }
            }

            PopulateCheckoutViewBags(userId.Value);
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
            PopulateCheckoutViewBags(userId.Value);

            string paymentMethod = (form.PaymentMethod ?? "COD").Trim().ToUpperInvariant();
            if (!AllowedPaymentMethods.Contains(paymentMethod))
            {
                ModelState.AddModelError("PaymentMethod", "Phương thức thanh toán không hợp lệ.");
            }
            else if (!VoucherService.IsPaymentMethodAvailable(db, paymentMethod))
            {
                ModelState.AddModelError("PaymentMethod", "Phương thức thanh toán trực tuyến này hiện chưa khả dụng vì chưa cấu hình cổng thanh toán. Vui lòng chọn COD.");
            }
            form.PaymentMethod = paymentMethod;

            string voucherCode = !string.IsNullOrWhiteSpace(form.AppliedVoucherCode)
                ? VoucherService.NormalizeVoucherCode(form.AppliedVoucherCode)
                : VoucherService.NormalizeVoucherCode(Session["CartVoucher"] as string);

            if (!ModelState.IsValid)
            {
                RestoreOrClearPreviewOnInvalidForm(form, userId.Value, voucherCode);
                return View(form);
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    var dbCartItems = db.cart_items.Where(ci => ci.cart_id == userCart.id).ToList();

                    if (!dbCartItems.Any())
                    {
                        TempData["Error"] = "Giỏ hàng của bạn hiện đang trống. Vui lòng thêm sản phẩm trước khi đặt hàng.";
                        return RedirectToAction("Index", "GioHang");
                    }

                    var configurations = (from ci in db.cart_items
                                          where ci.cart_id == userCart.id
                                          join p in db.products on ci.product_id equals p.id
                                          join c in db.categories on p.category_id equals c.id
                                          join s in db.product_sizes on ci.product_size_id equals s.id
                                          select new
                                          {
                                              ci.id,
                                              ProductName = p.name,
                                              SizeName = s.size_name,
                                              UnitPrice = p.price + s.extra_price,
                                              ProductAvailable = p.status && c.status,
                                              SizeAvailable = s.status && s.product_id == ci.product_id,
                                              Toppings = (from ct in db.cart_item_toppings
                                                          where ct.cart_item_id == ci.id
                                                          join t in db.toppings on ct.topping_id equals t.id into matches
                                                          from t in matches.DefaultIfEmpty()
                                                          select new
                                                          {
                                                              Id = ct.topping_id,
                                                              Name = t.name,
                                                              Price = (decimal?)t.price,
                                                              Available = (bool?)t.status,
                                                              Quantity = ct.quantity
                                                          }).ToList()
                                          }).ToDictionary(x => x.id);

                    foreach (var ci in dbCartItems)
                    {
                        if (!configurations.TryGetValue(ci.id, out var config))
                        {
                            ModelState.AddModelError(string.Empty, "Một sản phẩm trong giỏ hiện không còn được bán. Vui lòng kiểm tra lại giỏ hàng.");
                        }
                        else if (!config.ProductAvailable)
                        {
                            ModelState.AddModelError(string.Empty, $"Sản phẩm \"{config.ProductName}\" hiện không còn được bán.");
                        }
                        else if (!config.SizeAvailable || config.Toppings.Any(t => t.Available != true))
                        {
                            ModelState.AddModelError(string.Empty, $"Kích cỡ hoặc topping của \"{config.ProductName}\" không còn khả dụng. Vui lòng cập nhật giỏ hàng.");
                        }
                    }

                    if (!ModelState.IsValid)
                    {
                        RestoreOrClearPreviewOnInvalidForm(form, userId.Value, voucherCode);
                        return View(form);
                    }

                    var lineTotals = dbCartItems.ToDictionary(ci => ci.id, ci =>
                    {
                        var config = configurations[ci.id];
                        return (config.UnitPrice + config.Toppings.Sum(t => t.Price.GetValueOrDefault() * t.Quantity)) * ci.quantity;
                    });
                    form.Subtotal = lineTotals.Values.Sum();

                    int? promotionId = null;
                    int? walletVoucherId = null;
                    decimal discountAmount = 0m;

                    if (!string.IsNullOrWhiteSpace(voucherCode))
                    {
                        var voucherResult = VoucherService.PrepareAndLockVoucherInTransaction(db, userId.Value, voucherCode, form.Subtotal);
                        if (!voucherResult.IsValid)
                        {
                            transaction.Rollback();
                            ResetInvalidVoucherState(form, voucherResult.Message);
                            return View(form);
                        }

                        promotionId = voucherResult.PromotionId;
                        walletVoucherId = voucherResult.IsWalletVoucher ? voucherResult.WalletVoucherId : null;
                        discountAmount = voucherResult.DiscountAmount;
                    }

                    decimal finalTotal = Math.Max(0m, form.Subtotal - discountAmount) + form.ShippingFee;

                    // 1. Lưu bảng orders
                    // Chưa có cổng thanh toán xác nhận thực tế nên đơn mới (COD) ở trạng thái unpaid / new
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

                    // 1b. Chỉ tiêu thụ voucher ví bên trong giao dịch đặt hàng thành công (recheck expiry & ownership)
                    if (walletVoucherId.HasValue)
                    {
                        bool consumed = VoucherService.ConsumeLockedWalletVoucherInTransaction(
                            db, userId.Value, walletVoucherId.Value, order.id);

                        if (!consumed)
                        {
                            transaction.Rollback();
                            ResetInvalidVoucherState(form, "Mã voucher vừa hết hạn hoặc đã được sử dụng. Đơn hàng chưa được tạo.");
                            return View(form);
                        }
                    }

                    // 2. Lưu bảng order_items & order_item_toppings (snapshot tên & giá tại thời điểm mua)
                    foreach (var ci in dbCartItems)
                    {
                        var config = configurations[ci.id];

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
                            product_name_snapshot = config.ProductName,
                            size_name_snapshot = config.SizeName,
                            quantity = ci.quantity,
                            unit_price = config.UnitPrice,
                            sugar_level = ci.sugar_level,
                            ice_level = ci.ice_level,
                            note = itemNote,
                            line_total = lineTotals[ci.id]
                        };
                        db.order_items.Add(orderItem);
                        db.SaveChanges();

                        foreach (var top in config.Toppings)
                        {
                            db.order_item_toppings.Add(new order_item_toppings
                            {
                                order_item_id = orderItem.id,
                                topping_id = top.Id,
                                topping_name_snapshot = top.Name,
                                unit_price = top.Price.GetValueOrDefault(),
                                quantity = top.Quantity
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
                    ClearVoucherSession();

                    return RedirectToAction("Success", new { id = order.id });
                }
                catch
                {
                    transaction.Rollback();
                    RestoreOrClearPreviewOnInvalidForm(form, userId.Value, voucherCode);
                    ModelState.AddModelError(string.Empty, "Không thể tạo đơn hàng lúc này. Vui lòng kiểm tra lại và thử lại.");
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

            string cleanCode = VoucherService.NormalizeVoucherCode(code);
            if (string.IsNullOrEmpty(cleanCode))
            {
                ClearVoucherSession();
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

            var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, null, cleanCode, subtotal);
            if (!preview.IsValid)
            {
                bool cleared = false;
                if (string.Equals(Session["CartVoucher"] as string, cleanCode, StringComparison.OrdinalIgnoreCase))
                {
                    ClearVoucherSession();
                    cleared = true;
                }

                return Json(new
                {
                    success = false,
                    cleared,
                    shippingFee = tempModel.ShippingFee,
                    finalTotal = tempModel.FinalTotal,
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

        private void PopulateCheckoutViewBags(int userId)
        {
            ViewBag.AvailablePromotions = CartService.GetActivePromotions(db);
            ViewBag.WalletVouchers = VoucherService.GetWallet(db, userId, null);
            ViewBag.BankQrAvailable = VoucherService.IsPaymentMethodAvailable(db, "BANK_QR");
            ViewBag.CardAvailable = VoucherService.IsPaymentMethodAvailable(db, "CARD");
        }

        private void ClearVoucherSession()
        {
            Session.Remove("CartVoucher");
            Session.Remove("CartVoucherType");
            Session.Remove("CartVoucherDiscount");
        }

        private void ResetInvalidVoucherState(ThanhToan form, string errorMessage)
        {
            ClearVoucherSession();
            ModelState.Remove("AppliedVoucherCode");
            form.AppliedVoucherCode = string.Empty;
            form.VoucherType = string.Empty;
            form.ItemDiscount = 0m;
            ModelState.AddModelError(string.Empty, errorMessage);
        }

        private void RestoreOrClearPreviewOnInvalidForm(ThanhToan form, int userId, string voucherCode)
        {
            if (string.IsNullOrWhiteSpace(voucherCode)) return;

            var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, null, voucherCode, form.Subtotal);
            if (preview.IsValid)
            {
                form.AppliedVoucherCode = preview.Code;
                form.VoucherType = "ITEM";
                form.ItemDiscount = preview.DiscountAmount;
            }
            else
            {
                ClearVoucherSession();
                ModelState.Remove("AppliedVoucherCode");
                form.AppliedVoucherCode = string.Empty;
                form.VoucherType = string.Empty;
                form.ItemDiscount = 0m;
                ViewBag.VoucherWarning = preview.Message;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
