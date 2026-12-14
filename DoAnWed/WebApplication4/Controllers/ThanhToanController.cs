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
    public class ThanhToanController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();

        private static readonly HashSet<string> AllowedPaymentMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "COD", "BANK_QR"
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
                CheckoutKey = Guid.NewGuid(),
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
                    SetVoucherDiscount(model, preview);
                }
                else
                {
                    ClearVoucherSession();
                    ViewBag.VoucherWarning = preview.Message;
                }
            }

            PopulateCheckoutViewBags();
            return View(model);
        }

        // POST: /ThanhToan/Checkout
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Checkout(ThanhToan form, string tamTinhDaXem = null)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                TempData["Error"] = "Vui lòng đăng nhập tài khoản trước khi xác nhận đặt hàng.";
                return RedirectToAction("DangNhap", "NguoiDung", new { returnUrl = Url.Action("Checkout", "ThanhToan") });
            }

            if (form == null || form.CheckoutKey == Guid.Empty) return RedirectToAction("Checkout");
            int? existingOrder = SePayService.FindCheckout(db, userId.Value, form.CheckoutKey);
            if (existingOrder.HasValue) return RedirectToOrder(existingOrder.Value);

            var userCart = CartService.GetUserCart(db, Session);
            if (userCart == null)
            {
                return RedirectToAction("Index", "GioHang");
            }

            var cartItems = CartService.BuildCartViewModels(db, userCart.id);
            if (!cartItems.Any())
            {
                existingOrder = SePayService.FindCheckout(db, userId.Value, form.CheckoutKey);
                return existingOrder.HasValue ? RedirectToOrder(existingOrder.Value) : RedirectToAction("Index", "GioHang");
            }

            form.CartItems = cartItems;
            form.Subtotal = cartItems.Sum(x => x.LineTotal);
            form.ShippingFee = ThanhToan.StandardShippingFee;
            PopulateCheckoutViewBags();

            string paymentMethod = (form.PaymentMethod ?? "COD").Trim().ToUpperInvariant();

            if (!AllowedPaymentMethods.Contains(paymentMethod))
            {
                ModelState.AddModelError("PaymentMethod", "Phương thức thanh toán không hợp lệ.");
            }

            if (paymentMethod == "BANK_QR" && !SePayService.IsConfigured)
            {
                ModelState.AddModelError("PaymentMethod", "Thanh toán QR chưa được cấu hình. Vui lòng chọn COD.");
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
                    // Serialize checkout for this cart, including concurrent sessions of the same customer.
                    VoucherService.AcquireTransactionAppLock(db, "CheckoutCart_" + userCart.id);
                    existingOrder = SePayService.FindCheckout(db, userId.Value, form.CheckoutKey);
                    if (existingOrder.HasValue) return RedirectToOrder(existingOrder.Value);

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
                                              GiaMon = p.price,
                                              GiaSize = s.extra_price,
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

                    DateTime thoiDiemTinhGia = DateTime.UtcNow;
                    var uuDai = StorefrontService.LayUuDaiDangChay(db, thoiDiemTinhGia);
                    var donGia = dbCartItems.ToDictionary(ci => ci.id, ci =>
                        StorefrontService.LayGiaMon(uuDai, ci.product_id, configurations[ci.id].GiaMon) + configurations[ci.id].GiaSize);
                    var lineTotals = dbCartItems.ToDictionary(ci => ci.id, ci =>
                    {
                        var config = configurations[ci.id];
                        return (donGia[ci.id] + config.Toppings.Sum(t => t.Price.GetValueOrDefault() * t.Quantity)) * ci.quantity;
                    });
                    form.Subtotal = lineTotals.Values.Sum();

                    // Báo lại giá nếu Flash Sale bắt đầu hoặc kết thúc trong lúc khách đang ở trang thanh toán.
                    if (!decimal.TryParse(tamTinhDaXem, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal giaDaXem)
                        || giaDaXem != form.Subtotal)
                    {
                        form.CartItems = CartService.BuildCartViewModels(db, userCart.id, thoiDiemTinhGia);
                        form.Subtotal = form.CartItems.Sum(x => x.LineTotal);
                        RestoreOrClearPreviewOnInvalidForm(form, userId.Value, voucherCode);
                        ModelState.AddModelError("", "Giá hoặc giỏ hàng đã thay đổi. Vui lòng kiểm tra tổng tiền mới và đặt hàng lại.");
                        return View(form);
                    }

                    int? promotionId = null;
                    int? walletVoucherId = null;
                    SetVoucherDiscount(form, null);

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
                        SetVoucherDiscount(form, voucherResult);
                    }


                    // Kiểm tra số tiền QR sau khi tính lại giá và voucher từ database.
                    if (paymentMethod == "BANK_QR" && !SePayService.IsVndAmount(form.FinalTotal))
                    {
                        transaction.Rollback();
                        ModelState.AddModelError("PaymentMethod", "Số tiền thanh toán QR phải là số nguyên dương. Vui lòng chọn COD.");
                        return View(form);
                    }
                    // 1. Lưu bảng orders
                    // Trạng thái lưu phản ánh số tiền đã được cửa hàng đối soát.
                    var order = new orders
                    {
                        user_id = userId.Value,
                        promotion_id = promotionId,
                        receiver_name = form.ReceiverName.Trim(),
                        phone = form.Phone.Trim(),
                        delivery_address = form.DeliveryAddress.Trim(),
                        subtotal = form.Subtotal,
                        discount_amount = form.TotalDiscount,
                        total = form.FinalTotal,
                        payment_method = paymentMethod,
                        payment_status = "unpaid",
                        status = "new",
                        created_at = DateTime.Now
                    };
                    db.orders.Add(order);
                    db.SaveChanges();
                    SePayService.RecordCheckout(db, order, form.CheckoutKey);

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
                            unit_price = donGia[ci.id],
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
                    if (paymentMethod == "BANK_QR")
                    {
                        return RedirectToAction("PaymentQR", new { id = order.id });
                    }
                    TempData["DatHangThanhCong"] = true;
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
                Subtotal = subtotal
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

            SetVoucherDiscount(tempModel, preview);

            Session["CartVoucher"] = preview.Code;
            Session["CartVoucherType"] = preview.VoucherType;
            Session["CartVoucherDiscount"] = preview.DiscountAmount;

            return Json(new
            {
                success = true,
                code = preview.Code,
                voucherType = preview.VoucherType,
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
                .Include(o => o.order_status_histories)
                .FirstOrDefault(o => o.id == id.Value);

            if (order == null)
            {
                return HttpNotFound();
            }

            if (order.user_id != userId.Value && !CartService.IsAdmin(Session))
            {
                return new HttpStatusCodeResult(HttpStatusCode.Forbidden);
            }

            // Không chuyển đơn QR chưa thanh toán sang trang thành công.
            if (order.user_id == userId.Value && OrderPaymentHelper.IsBankTransfer(order) &&
                !OrderPaymentHelper.HasPaymentConfirmation(order) && !OrderPaymentHelper.IsCancelled(order))
            {
                return RedirectToAction("PaymentQR", new { id = order.id });
            }
            ViewBag.IsOrderOwner = order.user_id == userId.Value;
            return View(order);
        }

        // GET: /ThanhToan/PaymentQR/5
        [HttpGet]
        public ActionResult PaymentQR(int id)
        {
            Response.Cache.SetNoStore();
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                return RedirectToAction("DangNhap", "NguoiDung",
                    new { returnUrl = Url.Action("PaymentQR", "ThanhToan", new { id }) });
            }
            var order = FindOwnedTransfer(id, userId.Value);
            if (order == null)
            {
                return HttpNotFound();
            }
            if (CanShowQr(order))
            {
                string code = SePayService.GetTransferContent(order);
                ViewBag.QRUrl = SePayService.GenerateQRUrl(order, code);
                ViewBag.BankCode = SePayService.BankCode;
                ViewBag.AccountNumber = SePayService.AccountNumber;
                ViewBag.AccountName = SePayService.AccountName;
                ViewBag.TransferContent = code;
            }
            return View(order);
        }

        // GET: /ThanhToan/CheckPaymentStatus/5
        // Chỉ đọc trạng thái; không xác nhận thanh toán từ trình duyệt.
        [HttpGet]
        public ActionResult CheckPaymentStatus(int id)
        {
            Response.Cache.SetNoStore();
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                Response.SuppressFormsAuthenticationRedirect = true;
                return new HttpStatusCodeResult(401);
            }
            var order = FindOwnedTransfer(id, userId.Value);
            if (order == null) return HttpNotFound();
            bool paid = IsPopupEligible(order);
            return Json(new
            {
                paid,
                status = SePayService.GetPaymentDisplayStatus(order),
                cancelled = OrderPaymentHelper.IsCancelled(order),
                canPay = CanShowQr(order),
                review = SePayService.HasOpenReview(order),
                bankReview = SePayService.RequiresBankReview(order)
            }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ClaimPaymentPopup(int id, Guid attempt)
        {
            Response.Cache.SetNoStore();
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
            {
                Response.SuppressFormsAuthenticationRedirect = true;
                return new HttpStatusCodeResult(401);
            }
            if (attempt == Guid.Empty) return new HttpStatusCodeResult(400);

            using (var transaction = db.Database.BeginTransaction())
            {
                var order = OrderPaymentHelper.LockOrder(db, id);
                if (order == null || order.user_id != userId.Value || !OrderPaymentHelper.IsBankTransfer(order))
                    return HttpNotFound();
                db.Entry(order).Collection(o => o.order_status_histories).Load();
                if (!IsPopupEligible(order)) return Json(new { show = false, changed = true });

                bool show = SePayService.ClaimPopup(db, order, attempt);
                db.SaveChanges();
                transaction.Commit();
                return Json(new { show, amount = order.total.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult RequestReconciliation(int id, string reference)
        {
            int? userId = CartService.GetCurrentUserId(Session);
            if (!userId.HasValue)
                return RedirectToAction("DangNhap", "NguoiDung",
                    new { returnUrl = Url.Action("PaymentQR", new { id }) });

            string bankReference = SePayService.NormalizeReference(reference);
            try
            {
                using (var transaction = db.Database.BeginTransaction())
                {
                    var order = OrderPaymentHelper.LockOrder(db, id);
                    if (order == null || order.user_id != userId.Value || !OrderPaymentHelper.IsBankTransfer(order))
                        return HttpNotFound();
                    if (bankReference == null && !string.IsNullOrWhiteSpace(reference))
                    {
                        TempData["ReviewError"] = "Mã giao dịch không hợp lệ. Bạn có thể để trống nếu chưa có mã.";
                    }
                    else
                    {
                        db.Entry(order).Collection(o => o.order_status_histories).Load();
                        SePayService.RequestReview(db, order, bankReference ?? "");
                        db.SaveChanges();
                        transaction.Commit();
                        TempData["ReviewSent"] = true;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("SePay review: {0}", ex.GetType().Name);
                TempData["ReviewError"] = "Chưa gửi được yêu cầu tra soát. Vui lòng thử lại.";
            }
            return RedirectToAction("PaymentQR", new { id });
        }

        private orders FindOwnedTransfer(int id, int userId)
        {
            return db.orders.AsNoTracking().Include(o => o.order_status_histories).FirstOrDefault(o =>
                o.id == id && o.user_id == userId && o.payment_method == "BANK_QR");
        }

        private static bool IsPopupEligible(orders order)
        {
            return OrderPaymentHelper.HasPaymentConfirmation(order) && !OrderPaymentHelper.IsCancelled(order) &&
                !string.IsNullOrEmpty(SePayService.GetTransferContent(order));
        }

        private static bool CanShowQr(orders order)
        {
            return SePayService.IsConfigured && order.status == "new" &&
                order.payment_status == "unpaid" && SePayService.IsVndAmount(order.total) &&
                !string.IsNullOrEmpty(SePayService.GetTransferContent(order)) &&
                !SePayService.HasOpenReview(order) && !SePayService.RequiresBankReview(order) &&
                !SePayService.GetCredits(order).Any(c => !c.Refunded);
        }

        private ActionResult RedirectToOrder(int id)
        {
            var order = db.orders.Find(id);
            return RedirectToAction(OrderPaymentHelper.IsBankTransfer(order) ? "PaymentQR" : "Success", new { id });
        }

        private void PopulateCheckoutViewBags()
        {
            ViewBag.BankQrAvailable = SePayService.IsConfigured;
            ViewBag.CardAvailable = false;
        }
        private static void SetVoucherDiscount(ThanhToan form, UnifiedVoucherResult voucher)
        {
            bool isShipping = voucher?.IsShippingDiscount == true;
            decimal discount = voucher?.DiscountAmount ?? 0m;
            form.AppliedVoucherCode = voucher?.Code ?? string.Empty;
            form.VoucherType = voucher?.VoucherType ?? string.Empty;
            form.ItemDiscount = isShipping ? 0m : discount;
            form.ShippingDiscount = isShipping ? discount : 0m;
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
            SetVoucherDiscount(form, null);
            ModelState.AddModelError(string.Empty, errorMessage);
        }

        private void RestoreOrClearPreviewOnInvalidForm(ThanhToan form, int userId, string voucherCode)
        {
            if (string.IsNullOrWhiteSpace(voucherCode)) return;

            var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, null, voucherCode, form.Subtotal);
            if (preview.IsValid)
            {
                SetVoucherDiscount(form, preview);
            }
            else
            {
                ClearVoucherSession();
                ModelState.Remove("AppliedVoucherCode");
                SetVoucherDiscount(form, null);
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
