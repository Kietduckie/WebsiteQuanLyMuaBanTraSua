using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using System.Web.Routing;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class GioHangController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db =
            new QuanLyMuaBanTraSuaEntities();

        private static readonly CultureInfo ViCulture =
            CultureInfo.GetCultureInfo("vi-VN");

        // ==================== KIỂM TRA TÀI KHOẢN KHÁCH HÀNG ====================
        private users GetCurrentCustomer()
        {
            int? userId = CartService.GetCurrentUserId(Session);

            if (!userId.HasValue || userId.Value <= 0)
            {
                return null;
            }

            return db.users
                .AsNoTracking()
                .FirstOrDefault(u =>
                    u.id == userId.Value &&
                    u.role == "customer" &&
                    u.status);
        }

        // ==================== XÓA SESSION GIỎ HÀNG ====================
        private void ClearCartSession()
        {
            Session.Remove("GioHang");
            Session.Remove("SoLuongGioHang");
            Session.Remove("CartCount");
            Session.Remove("CartSessionKey");
            Session.Remove("CartVoucher");
            Session.Remove("CartVoucherType");
            Session.Remove("CartVoucherDiscount");
        }

        // ==================== KIỂM TRA QUYỀN TRUY CẬP ====================
        protected override void OnActionExecuting(
            ActionExecutingContext filterContext)
        {
            string actionName =
                filterContext.ActionDescriptor.ActionName;

            // Cho phép lấy số lượng giỏ hàng khi chưa đăng nhập
            // Nhưng CartCount sẽ luôn trả về 0
            if (string.Equals(actionName, "CartCount",
                StringComparison.OrdinalIgnoreCase))
            {
                base.OnActionExecuting(filterContext);
                return;
            }

            var customer = GetCurrentCustomer();

            if (customer != null)
            {
                base.OnActionExecuting(filterContext);
                return;
            }

            int? userId = CartService.GetCurrentUserId(Session);

            var currentUser = userId.HasValue
                ? db.users.AsNoTracking()
                    .FirstOrDefault(u => u.id == userId.Value)
                : null;

            bool isAdmin = currentUser != null &&
                           currentUser.status &&
                           string.Equals(currentUser.role, "admin",
                               StringComparison.OrdinalIgnoreCase);

            string message = isAdmin
                ? "Vui lòng sử dụng tài khoản khách hàng để mua hàng."
                : "Vui lòng đăng nhập để sử dụng giỏ hàng.";

            ClearCartSession();

            // Tài khoản không tồn tại hoặc bị khóa
            if (!isAdmin && userId.HasValue)
            {
                Session.Clear();
                Session.Abandon();
            }

            string redirectUrl = isAdmin
                ? Url.Action("Index", "TrangChu")
                : Url.Action("DangNhap", "NguoiDung");

            // Hỗ trợ các chức năng AJAX đang có
            if (Request.IsAjaxRequest())
            {
                filterContext.Result = Json(new
                {
                    success = false,
                    requireLogin = !isAdmin,
                    unauthorized = true,
                    totalItems = 0,
                    message,
                    redirectUrl
                }, JsonRequestBehavior.AllowGet);

                return;
            }

            TempData["Error"] = message;
            TempData["ErrorMessage"] = message;

            // Admin không được sử dụng giỏ hàng
            if (isAdmin)
            {
                filterContext.Result =
                    RedirectToAction("Index", "TrangChu");
                return;
            }

            // Chưa đăng nhập: chuyển đến trang đăng nhập
            filterContext.Result =
                RedirectToAction("DangNhap", "NguoiDung");
        }

        // ==================== ĐẾM SỐ LƯỢNG GIỎ HÀNG ====================
        [HttpGet]
        public ActionResult CartCount()
        {
            // Không lưu cache số lượng giỏ hàng
            Response.Cache.SetCacheability(
                System.Web.HttpCacheability.NoCache);
            Response.Cache.SetNoStore();

            var customer = GetCurrentCustomer();

            if (customer == null)
            {
                ClearCartSession();
                return Content("0");
            }

            var cart = CartService.GetUserCart(db, Session);

            int count = cart == null
                ? 0
                : db.cart_items
                    .Where(item => item.cart_id == cart.id)
                    .Sum(item => (int?)item.quantity) ?? 0;

            return Content(
                count.ToString(CultureInfo.InvariantCulture));
        }

        // ==================== HIỂN THỊ GIỎ HÀNG ====================
        [HttpGet]
        public ActionResult Index()
        {
            var customer = GetCurrentCustomer();

            if (customer == null)
            {
                return RedirectToAction("DangNhap", "NguoiDung");
            }

            // Chỉ tạo giỏ hàng khi đã đăng nhập
            var userCart = CartService.GetOrCreateCart(db, Session);

            var viewModels = CartService.BuildCartViewModels(
                db, userCart.id);

            // Đồng bộ số lượng giỏ hàng trên Header
            CartService.SyncCartSessionBadge(
                db, Session, userCart.id);

            int? userId = customer.id;

            // Không sử dụng giỏ hàng hoặc voucher khách vãng lai
            string guestKey = null;

            string savedCode =
                Session["CartVoucher"] as string ?? string.Empty;

            // Kiểm tra lại voucher đã áp dụng
            if (!string.IsNullOrWhiteSpace(savedCode))
            {
                decimal subtotal = viewModels.Sum(x => x.LineTotal);

                var preview =
                    VoucherService.PreviewCartOrCheckoutVoucher(
                        db,
                        userId,
                        guestKey,
                        savedCode,
                        subtotal);

                if (preview.IsValid)
                {
                    ViewBag.CartVoucher = preview;
                }
                else
                {
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");

                    ViewBag.VoucherWarning = preview.Message;
                }
            }

            // Lấy voucher của khách hàng
            return View(viewModels);
        }

        // ==================== THÊM SẢN PHẨM VÀO GIỎ HÀNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult AddToCart(
            int product_id,
            int? product_size_id = null,
            int quantity = 1,
            int sugar_level = 100,
            int ice_level = 100,
            string note = null,
            int[] topping_ids = null,
            string buy_now = null,
            string returnUrl = null)
        {
            bool isAjax = Request.IsAjaxRequest();

            // Kiểm tra lại tài khoản trước khi thêm sản phẩm
            var customer = GetCurrentCustomer();

            if (customer == null)
            {
                ClearCartSession();

                if (isAjax)
                {
                    return Json(new
                    {
                        success = false,
                        requireLogin = true,
                        totalItems = 0,
                        message = "Vui lòng đăng nhập bằng tài khoản khách hàng.",
                        redirectUrl = Url.Action(
                            "DangNhap", "NguoiDung")
                    });
                }

                TempData["ErrorMessage"] =
                    "Vui lòng đăng nhập để thêm sản phẩm vào giỏ hàng.";

                return RedirectToAction(
                    "DangNhap", "NguoiDung");
            }

            // ==================== KIỂM TRA DỮ LIỆU ĐẦU VÀO ====================
            if (!ModelState.IsValid || product_id <= 0)
            {
                return BuildErrorResult(
                    isAjax,
                    "Thông tin sản phẩm không hợp lệ.");
            }

            // Kiểm tra số lượng
            if (quantity < 1 || quantity > 99)
            {
                return BuildErrorResult(
                    isAjax,
                    "Số lượng mỗi lần thêm phải từ 1 đến 99.");
            }

            // Kiểm tra lượng đường và đá
            if (sugar_level < 0 ||
                sugar_level > 100 ||
                ice_level < 0 ||
                ice_level > 100)
            {
                return BuildErrorResult(
                    isAjax,
                    "Mức đường và đá phải nằm trong khoảng 0% đến 100%.");
            }

            // ==================== KIỂM TRA SẢN PHẨM ====================
            var prod = db.products
                .Include(p => p.categories)
                .FirstOrDefault(p =>
                    p.id == product_id &&
                    p.status &&
                    p.categories != null &&
                    p.categories.status);

            if (prod == null)
            {
                return BuildErrorResult(
                    isAjax,
                    "Sản phẩm không tồn tại hoặc đã ngừng bán.");
            }

            // ==================== KIỂM TRA SIZE ====================
            product_sizes size;

            if (product_size_id.HasValue)
            {
                // Khách đã chọn size trong trang chi tiết
                size = db.product_sizes.FirstOrDefault(s =>
                    s.id == product_size_id.Value &&
                    s.product_id == product_id &&
                    s.status);
            }
            else
            {
                // Thêm nhanh bằng dấu + trên trang chủ
                // Ưu tiên size M, sau đó chọn size có phụ thu thấp nhất
                size = db.product_sizes
                    .Where(s =>
                        s.product_id == product_id &&
                        s.status)
                    .OrderByDescending(s => s.size_name == "M")
                    .ThenBy(s => s.extra_price)
                    .ThenBy(s => s.id)
                    .FirstOrDefault();
            }

            if (size == null)
            {
                return BuildErrorResult(
                    isAjax,
                    "Sản phẩm chưa có kích cỡ hợp lệ hoặc kích cỡ đã ngừng bán.");
            }

            // ==================== KIỂM TRA TOPPING ====================
            var normalizedToppings = (topping_ids ?? new int[0])
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            if (normalizedToppings.Any())
            {
                var validToppingIds = db.toppings
                    .Where(t =>
                        normalizedToppings.Contains(t.id) &&
                        t.status)
                    .Select(t => t.id)
                    .ToList();

                if (validToppingIds.Count !=
                    normalizedToppings.Count)
                {
                    return BuildErrorResult(
                        isAjax,
                        "Có topping không tồn tại hoặc đã ngừng bán.");
                }
            }

            // ==================== XỬ LÝ GHI CHÚ ====================
            string cleanNote = string.IsNullOrWhiteSpace(note)
                ? string.Empty
                : note.Trim();

            if (cleanNote.Length > 255)
            {
                cleanNote = cleanNote.Substring(0, 255);
            }

            // ==================== LƯU GIỎ HÀNG VÀO DATABASE ====================
            int cartId = 0;
            int addedQuantity = quantity;

            try
            {
                var userCart =
                    CartService.GetOrCreateCart(db, Session);

                cartId = userCart.id;

                using (var transaction =
                    db.Database.BeginTransaction(
                        System.Data.IsolationLevel.Serializable))
                {
                    // Tìm sản phẩm có cùng cấu hình trong giỏ
                    var matchedItem = db.cart_items
                        .Where(ci =>
                            ci.cart_id == cartId &&
                            ci.product_id == product_id &&
                            ci.product_size_id == size.id &&
                            ci.sugar_level == sugar_level &&
                            ci.ice_level == ice_level &&
                            (ci.note ?? "") == cleanNote)
                        .AsEnumerable()
                        .FirstOrDefault(ci =>
                            db.cart_item_toppings
                                .Where(t =>
                                    t.cart_item_id == ci.id)
                                .Select(t => t.topping_id)
                                .OrderBy(id => id)
                                .SequenceEqual(normalizedToppings));

                    if (matchedItem != null)
                    {
                        // Nếu cùng món, size, đường, đá, topping và ghi chú
                        // thì cộng thêm số lượng
                        int oldQuantity = matchedItem.quantity;

                        if (oldQuantity >= 99)
                        {
                            return BuildErrorResult(
                                isAjax,
                                "Món này đã đạt số lượng tối đa 99 trong giỏ hàng.");
                        }

                        matchedItem.quantity = Math.Min(
                            99, oldQuantity + quantity);

                        addedQuantity =
                            matchedItem.quantity - oldQuantity;
                    }
                    else
                    {
                        // Tạo dòng sản phẩm mới
                        var newItem = new cart_items
                        {
                            cart_id = cartId,
                            product_id = product_id,
                            product_size_id = size.id,
                            quantity = quantity,
                            sugar_level = sugar_level,
                            ice_level = ice_level,
                            note = string.IsNullOrEmpty(cleanNote)
                                ? null
                                : cleanNote
                        };

                        db.cart_items.Add(newItem);

                        // Lưu để lấy ID của dòng giỏ hàng
                        db.SaveChanges();

                        // Lưu danh sách topping được chọn
                        if (normalizedToppings.Any())
                        {
                            var toppingEntities =
                                normalizedToppings
                                .Select(tid => new cart_item_toppings
                                {
                                    cart_item_id = newItem.id,
                                    topping_id = tid,
                                    quantity = 1
                                });

                            db.cart_item_toppings.AddRange(
                                toppingEntities);
                        }
                    }

                    db.SaveChanges();
                    transaction.Commit();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    ex.ToString());

                return BuildErrorResult(
                    isAjax,
                    "Không thể thêm sản phẩm vào giỏ hàng. Vui lòng thử lại.");
            }

            // ==================== CẬP NHẬT SỐ LƯỢNG GIỎ ====================
            CartService.SyncCartSessionBadge(
                db, Session, cartId);

            int totalItems = db.cart_items
                .Where(ci => ci.cart_id == cartId)
                .Select(ci => (int?)ci.quantity)
                .Sum() ?? 0;

            string successMessage =
                "Đã thêm " + addedQuantity + " " +
                prod.name + " vào giỏ hàng!";

            // ==================== ĐIỀU HƯỚNG SAU KHI THÊM ====================
            string redirectUrl;

            if (buy_now == "1")
            {
                // Bấm Mua ngay
                redirectUrl = Url.Action(
                    "Checkout", "ThanhToan");
            }
            else if (!string.IsNullOrWhiteSpace(returnUrl) &&
                     Url.IsLocalUrl(returnUrl))
            {
                // Thêm nhanh từ trang chủ hoặc trang danh sách
                redirectUrl = returnUrl;
            }
            else
            {
                // Thêm sản phẩm từ trang chi tiết
                redirectUrl = Url.Action(
                    "Index", "GioHang");
            }

            // ==================== TRẢ KẾT QUẢ AJAX ====================
            if (isAjax)
            {
                return Json(new
                {
                    success = true,
                    totalItems,
                    addedQuantity,
                    productName = prod.name,
                    sizeName = size.size_name,
                    message = successMessage,
                    redirectUrl = buy_now == "1"
                        ? redirectUrl
                        : null
                });
            }

            // ==================== TRẢ KẾT QUẢ FORM POST ====================
            TempData["SuccessMessage"] = successMessage;
            TempData["Success"] = successMessage;

            return Redirect(redirectUrl);
        }

        // ==================== CẬP NHẬT SỐ LƯỢNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult UpdateQuantity(
            int cart_item_id,
            int quantity)
        {
            return CompleteCartForm(
                UpdateQuantityAjax(cart_item_id, quantity));
        }

        // ==================== XỬ LÝ CẬP NHẬT SỐ LƯỢNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult UpdateQuantityAjax(
            int cart_item_id,
            int quantity)
        {
            if (GetCurrentCustomer() == null)
            {
                return BuildLoginJson();
            }

            if (!ModelState.IsValid || cart_item_id <= 0)
            {
                return Json(new
                {
                    success = false,
                    message = "Thông tin món không hợp lệ."
                });
            }

            if (quantity < 0 || quantity > 99)
            {
                return Json(new
                {
                    success = false,
                    message = "Số lượng phải nằm trong khoảng 0 đến 99."
                });
            }

            var userCart =
                CartService.GetUserCart(db, Session);

            if (userCart == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Không tìm thấy giỏ hàng."
                });
            }

            // Chỉ cập nhật món thuộc giỏ hàng của tài khoản hiện tại
            var item = db.cart_items.FirstOrDefault(ci =>
                ci.id == cart_item_id &&
                ci.cart_id == userCart.id);

            if (item == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Không tìm thấy món này trong giỏ hàng của bạn."
                });
            }

            bool removed = false;

            try
            {
                if (quantity == 0)
                {
                    // Xóa topping trước khi xóa món
                    db.cart_item_toppings.RemoveRange(
                        db.cart_item_toppings.Where(t =>
                            t.cart_item_id == cart_item_id));

                    db.cart_items.Remove(item);

                    removed = true;
                }
                else
                {
                    item.quantity = quantity;
                }

                db.SaveChanges();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    ex.ToString());

                return Json(new
                {
                    success = false,
                    message = "Không thể cập nhật số lượng món."
                });
            }

            // ==================== TÍNH LẠI GIỎ HÀNG ====================
            var updatedList =
                CartService.BuildCartViewModels(
                    db, userCart.id);

            CartService.SyncCartSessionBadge(
                db, Session, userCart.id);

            var updatedItem = updatedList.FirstOrDefault(x =>
                x.CartItemId == cart_item_id);

            decimal subtotal =
                updatedList.Sum(x => x.LineTotal);

            int totalItems =
                updatedList.Sum(x => x.Quantity);

            var voucherResult = EvaluateVoucherPreview(
                Session["CartVoucher"] as string ?? string.Empty,
                subtotal,
                updateSession: true);

            return Json(new
            {
                success = true,
                removed,
                itemQuantity = updatedItem != null
                    ? updatedItem.Quantity
                    : 0,
                itemLineTotal = updatedItem != null
                    ? updatedItem.LineTotal
                    : 0m,
                subtotal,
                totalItems,
                isEmpty = !updatedList.Any(),
                voucher = voucherResult,
                message = removed
                    ? "Đã xóa món khỏi giỏ hàng."
                    : "Đã cập nhật số lượng."
            });
        }

        // ==================== XÓA MỘT MÓN ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult RemoveItem(int cart_item_id)
        {
            return CompleteCartForm(
                RemoveItemAjax(cart_item_id));
        }

        // ==================== XỬ LÝ XÓA MỘT MÓN ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult RemoveItemAjax(int cart_item_id)
        {
            if (GetCurrentCustomer() == null)
            {
                return BuildLoginJson();
            }

            var userCart =
                CartService.GetUserCart(db, Session);

            if (userCart == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Không tìm thấy giỏ hàng."
                });
            }

            var item = db.cart_items.FirstOrDefault(ci =>
                ci.id == cart_item_id &&
                ci.cart_id == userCart.id);

            if (item == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Không tìm thấy món này trong giỏ hàng của bạn."
                });
            }

            try
            {
                // Xóa topping liên quan
                db.cart_item_toppings.RemoveRange(
                    db.cart_item_toppings.Where(t =>
                        t.cart_item_id == cart_item_id));

                // Xóa sản phẩm
                db.cart_items.Remove(item);

                db.SaveChanges();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    ex.ToString());

                return Json(new
                {
                    success = false,
                    message = "Không thể xóa sản phẩm khỏi giỏ hàng."
                });
            }

            var updatedList =
                CartService.BuildCartViewModels(
                    db, userCart.id);

            CartService.SyncCartSessionBadge(
                db, Session, userCart.id);

            decimal subtotal =
                updatedList.Sum(x => x.LineTotal);

            int totalItems =
                updatedList.Sum(x => x.Quantity);

            var voucherResult = EvaluateVoucherPreview(
                Session["CartVoucher"] as string ?? string.Empty,
                subtotal,
                updateSession: true);

            return Json(new
            {
                success = true,
                subtotal,
                totalItems,
                isEmpty = !updatedList.Any(),
                voucher = voucherResult,
                message = "Đã xóa sản phẩm khỏi giỏ hàng."
            });
        }

        // ==================== XÓA TOÀN BỘ GIỎ HÀNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ClearCart()
        {
            return CompleteCartForm(ClearCartAjax());
        }

        // ==================== XỬ LÝ XÓA TOÀN BỘ GIỎ ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ClearCartAjax()
        {
            if (GetCurrentCustomer() == null)
            {
                return BuildLoginJson();
            }

            var userCart =
                CartService.GetUserCart(db, Session);

            try
            {
                if (userCart != null)
                {
                    var itemsQuery = db.cart_items.Where(ci =>
                        ci.cart_id == userCart.id);

                    var itemIds = itemsQuery
                        .Select(i => i.id)
                        .ToList();

                    if (itemIds.Any())
                    {
                        // Xóa topping của tất cả món
                        db.cart_item_toppings.RemoveRange(
                            db.cart_item_toppings.Where(t =>
                                itemIds.Contains(t.cart_item_id)));

                        // Xóa tất cả món trong giỏ
                        db.cart_items.RemoveRange(itemsQuery);

                        db.SaveChanges();
                    }

                    CartService.SyncCartSessionBadge(
                        db, Session, userCart.id);
                }

                // Xóa thông tin giỏ hàng và voucher trong Session
                ClearCartSession();

                return Json(new
                {
                    success = true,
                    totalItems = 0,
                    subtotal = 0m,
                    isEmpty = true,
                    message = "Đã xóa toàn bộ giỏ hàng."
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    ex.ToString());

                return Json(new
                {
                    success = false,
                    message = "Không thể xóa giỏ hàng. Vui lòng thử lại."
                });
            }
        }

        // ==================== ÁP DỤNG VOUCHER ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ApplyVoucher(string code)
        {
            return CompleteCartForm(
                ApplyVoucherAjax(code));
        }

        // ==================== XỬ LÝ VOUCHER ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ApplyVoucherAjax(string code)
        {
            if (GetCurrentCustomer() == null)
            {
                return BuildLoginJson();
            }

            var userCart =
                CartService.GetOrCreateCart(db, Session);

            decimal subtotal =
                CartService.BuildCartViewModels(
                    db, userCart.id)
                    .Sum(x => x.LineTotal);

            if (subtotal <= 0 &&
                !string.IsNullOrWhiteSpace(code))
            {
                return Json(new
                {
                    success = false,
                    message = "Vui lòng thêm sản phẩm vào giỏ hàng trước khi áp dụng voucher."
                });
            }

            return Json(EvaluateVoucherPreview(
                code,
                subtotal,
                updateSession: true));
        }

        // ==================== BỎ VOUCHER ĐÃ ÁP DỤNG ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult RemoveVoucher()
        {
            Session.Remove("CartVoucher");
            Session.Remove("CartVoucherType");
            Session.Remove("CartVoucherDiscount");

            TempData["SuccessMessage"] =
                "Đã bỏ mã giảm giá.";

            return RedirectToAction("Index");
        }

        // ==================== KIỂM TRA VOUCHER ====================
        private object EvaluateVoucherPreview(
            string code,
            decimal subtotal,
            bool updateSession)
        {
            string cleanCode =
                VoucherService.NormalizeVoucherCode(code);

            // Không có mã hoặc giỏ hàng đã trống
            if (string.IsNullOrEmpty(cleanCode) ||
                subtotal <= 0)
            {
                if (updateSession)
                {
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");
                }

                return new
                {
                    success = true,
                    code = string.Empty,
                    voucherType = string.Empty,
                    discount = 0m,
                    finalTotal = subtotal,
                    message = string.Empty
                };
            }

            // Chỉ sử dụng voucher của tài khoản khách hàng
            var customer = GetCurrentCustomer();

            if (customer == null)
            {
                return new
                {
                    success = false,
                    message = "Vui lòng đăng nhập để sử dụng voucher."
                };
            }

            int? userId = customer.id;
            string guestKey = null;

            var preview =
                VoucherService.PreviewCartOrCheckoutVoucher(
                    db,
                    userId,
                    guestKey,
                    cleanCode,
                    subtotal);

            // Voucher không hợp lệ
            if (!preview.IsValid)
            {
                bool cleared = false;

                if (updateSession &&
                    string.Equals(
                        Session["CartVoucher"] as string,
                        cleanCode,
                        StringComparison.OrdinalIgnoreCase))
                {
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");

                    cleared = true;
                }

                return new
                {
                    success = false,
                    cleared,
                    message = preview.Message
                };
            }

            // Lưu voucher hợp lệ
            if (updateSession)
            {
                Session["CartVoucher"] = preview.Code;
                Session["CartVoucherType"] = preview.VoucherType;
                Session["CartVoucherDiscount"] =
                    preview.DiscountAmount;
            }

            return new
            {
                success = true,
                code = preview.Code,
                voucherType = preview.VoucherType,
                discount = preview.DiscountAmount,
                finalTotal = preview.TotalAfterDiscount,
                message = preview.IsShippingDiscount
                    ? $"Giảm {preview.DiscountAmount.ToString("N0", ViCulture)} ₫ phí vận chuyển khi thanh toán"
                    : $"Đã giảm {preview.DiscountAmount.ToString("N0", ViCulture)} ₫ trực tiếp vào tiền món"
            };
        }

        // ==================== JSON YÊU CẦU ĐĂNG NHẬP ====================
        private JsonResult BuildLoginJson()
        {
            return Json(new
            {
                success = false,
                requireLogin = true,
                totalItems = 0,
                message = "Vui lòng đăng nhập bằng tài khoản khách hàng.",
                redirectUrl = Url.Action(
                    "DangNhap", "NguoiDung")
            });
        }

        // ==================== XỬ LÝ THÔNG BÁO LỖI ====================
        private ActionResult BuildErrorResult(
            bool isAjax,
            string message)
        {
            if (isAjax)
            {
                return Json(new
                {
                    success = false,
                    message
                });
            }

            TempData["Error"] = message;
            TempData["ErrorMessage"] = message;

            return RedirectToAction("Index");
        }

        // ==================== XỬ LÝ FORM POST THÔNG THƯỜNG ====================
        private ActionResult CompleteCartForm(
            JsonResult result)
        {
            if (result == null || result.Data == null)
            {
                TempData["Error"] =
                    "Không thể xử lý yêu cầu.";

                return RedirectToAction("Index");
            }

            var fields =
                new RouteValueDictionary(result.Data);

            if (fields.TryGetValue(
                "requireLogin", out object requireLogin) &&
                requireLogin is bool &&
                (bool)requireLogin)
            {
                return RedirectToAction(
                    "DangNhap", "NguoiDung");
            }

            if (fields.TryGetValue(
                "success", out object success) &&
                success is bool)
            {
                bool isSuccess = (bool)success;

                if (fields.TryGetValue(
                    "message", out object message))
                {
                    if (isSuccess)
                    {
                        TempData["SuccessMessage"] =
                            Convert.ToString(message);
                    }
                    else
                    {
                        TempData["Error"] =
                            Convert.ToString(message);
                    }
                }
            }

            return RedirectToAction("Index");
        }

        // ==================== GIẢI PHÓNG KẾT NỐI DATABASE ====================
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