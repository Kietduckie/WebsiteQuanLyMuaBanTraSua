using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class GioHangController : Controller
    {
        private readonly QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();
        private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

        // GET: /GioHang/Index
        public ActionResult Index()
        {
            var userCart = CartService.GetOrCreateCart(db, Session);
            var viewModels = CartService.BuildCartViewModels(db, userCart.id);
            CartService.SyncCartSessionBadge(db, Session, userCart.id);

            int? userId = CartService.GetCurrentUserId(Session);
            string guestKey = userId.HasValue ? null : VoucherService.GetExistingGuestKey(HttpContext);

            string savedCode = Session["CartVoucher"] as string ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(savedCode))
            {
                decimal subtotal = viewModels.Sum(x => x.LineTotal);
                var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, guestKey, savedCode, subtotal);
                if (preview.IsValid)
                {
                    ViewBag.AppliedVoucher = preview.Code;
                }
                else
                {
                    Session.Remove("CartVoucher");
                    Session.Remove("CartVoucherType");
                    Session.Remove("CartVoucherDiscount");
                    ViewBag.AppliedVoucher = string.Empty;
                    ViewBag.VoucherWarning = preview.Message;
                }
            }
            else
            {
                ViewBag.AppliedVoucher = string.Empty;
            }

            ViewBag.WalletVouchers = VoucherService.GetWallet(db, userId, guestKey);
            ViewBag.AvailablePromotions = CartService.GetActivePromotions(db);
            return View(viewModels);
        }

        // POST: /GioHang/AddToCart
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult AddToCart(
            int product_id,
            int? product_size_id = null,
            int quantity = 1,
            int sugar_level = 100,
            int ice_level = 100,
            string note = null,
            int[] topping_ids = null)
        {
            bool isAjax = Request.IsAjaxRequest();

            if (quantity < 1 || quantity > 99)
            {
                return BuildErrorResult(isAjax, "Số lượng mỗi lần thêm phải từ 1 đến 99.");
            }

            if (sugar_level < 0 || sugar_level > 100 || ice_level < 0 || ice_level > 100)
            {
                return BuildErrorResult(isAjax, "Mức đường và đá phải nằm trong khoảng 0% đến 100%.");
            }

            var prod = db.products
                .Include(p => p.categories)
                .FirstOrDefault(p => p.id == product_id && p.status && p.categories.status);
            if (prod == null)
            {
                return isAjax
                    ? (ActionResult)Json(new { success = false, message = "Sản phẩm không tồn tại hoặc đã ngừng bán." })
                    : HttpNotFound();
            }

            // Kiểm tra size thuộc đúng sản phẩm và đang bán
            product_sizes size;
            if (product_size_id.HasValue)
            {
                size = db.product_sizes.FirstOrDefault(s =>
                    s.id == product_size_id.Value &&
                    s.product_id == product_id &&
                    s.status);
            }
            else
            {
                size = db.product_sizes
                    .Where(s => s.product_id == product_id && s.status)
                    .OrderBy(s => s.extra_price)
                    .ThenBy(s => s.id)
                    .FirstOrDefault();
            }

            if (size == null)
            {
                return BuildErrorResult(isAjax, "Kích cỡ được chọn không hợp lệ cho sản phẩm này.");
            }

            // Kiểm tra topping hợp lệ và đang bán trong bảng toppings
            var normalizedToppings = (topping_ids ?? new int[0])
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            if (normalizedToppings.Any())
            {
                var validToppingIds = db.toppings
                    .Where(t => normalizedToppings.Contains(t.id) && t.status)
                    .Select(t => t.id)
                    .ToList();

                if (validToppingIds.Count != normalizedToppings.Count)
                {
                    return BuildErrorResult(isAjax, "Có topping không tồn tại hoặc đã ngừng bán.");
                }
            }

            string cleanNote = string.IsNullOrWhiteSpace(note) ? string.Empty : note.Trim();
            if (cleanNote.Length > 255)
            {
                cleanNote = cleanNote.Substring(0, 255);
            }

            var userCart = CartService.GetOrCreateCart(db, Session);

            // Tìm dòng giỏ hàng trùng cấu hình để gộp số lượng
            var matchedItem = db.cart_items
                .Where(ci => ci.cart_id == userCart.id
                          && ci.product_id == product_id
                          && ci.product_size_id == size.id
                          && ci.sugar_level == sugar_level
                          && ci.ice_level == ice_level
                          && (ci.note ?? "") == cleanNote)
                .AsEnumerable()
                .FirstOrDefault(ci => db.cart_item_toppings
                    .Where(t => t.cart_item_id == ci.id)
                    .Select(t => t.topping_id)
                    .OrderBy(id => id)
                    .SequenceEqual(normalizedToppings));

            if (matchedItem != null)
            {
                matchedItem.quantity = Math.Min(99, matchedItem.quantity + quantity);
            }
            else
            {
                var newItem = new cart_items
                {
                    cart_id = userCart.id,
                    product_id = product_id,
                    product_size_id = size.id,
                    quantity = quantity,
                    sugar_level = sugar_level,
                    ice_level = ice_level,
                    note = string.IsNullOrEmpty(cleanNote) ? null : cleanNote
                };
                db.cart_items.Add(newItem);
                db.SaveChanges();

                if (normalizedToppings.Any())
                {
                    var toppingEntities = normalizedToppings.Select(tid => new cart_item_toppings
                    {
                        cart_item_id = newItem.id,
                        topping_id = tid,
                        quantity = 1
                    });
                    db.cart_item_toppings.AddRange(toppingEntities);
                }
            }

            db.SaveChanges();
            CartService.SyncCartSessionBadge(db, Session, userCart.id);

            int totalItems = db.cart_items
                .Where(ci => ci.cart_id == userCart.id)
                .Select(ci => (int?)ci.quantity)
                .Sum() ?? 0;

            if (isAjax)
            {
                return Json(new
                {
                    success = true,
                    totalItems,
                    message = $"Đã thêm {quantity} ly {prod.name} (Size {size.size_name}) vào giỏ hàng!"
                });
            }

            return RedirectToAction("Index");
        }

        // POST: /GioHang/UpdateQuantityAjax
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult UpdateQuantityAjax(int cart_item_id, int quantity)
        {
            var userCart = CartService.GetUserCart(db, Session);
            if (userCart == null)
            {
                return Json(new { success = false, message = "Không tìm thấy giỏ hàng." });
            }

            var item = db.cart_items.FirstOrDefault(ci => ci.id == cart_item_id && ci.cart_id == userCart.id);
            if (item == null)
            {
                return Json(new { success = false, message = "Không tìm thấy món này trong giỏ hàng của bạn." });
            }

            bool removed = false;
            if (quantity <= 0)
            {
                db.cart_item_toppings.RemoveRange(db.cart_item_toppings.Where(t => t.cart_item_id == cart_item_id));
                db.cart_items.Remove(item);
                removed = true;
            }
            else
            {
                item.quantity = Math.Min(99, quantity);
            }

            db.SaveChanges();

            var updatedList = CartService.BuildCartViewModels(db, userCart.id);
            CartService.SyncCartSessionBadge(db, Session, userCart.id);

            var updatedItem = updatedList.FirstOrDefault(x => x.CartItemId == cart_item_id);
            decimal subtotal = updatedList.Sum(x => x.LineTotal);
            int totalItems = updatedList.Sum(x => x.Quantity);
            var voucherResult = EvaluateVoucherPreview(Session["CartVoucher"] as string ?? string.Empty, subtotal, updateSession: true);

            return Json(new
            {
                success = true,
                removed,
                itemQuantity = updatedItem != null ? updatedItem.Quantity : 0,
                itemLineTotal = updatedItem != null ? updatedItem.LineTotal : 0m,
                subtotal,
                totalItems,
                isEmpty = !updatedList.Any(),
                voucher = voucherResult
            });
        }

        // POST: /GioHang/RemoveItemAjax
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult RemoveItemAjax(int cart_item_id)
        {
            var userCart = CartService.GetUserCart(db, Session);
            if (userCart == null)
            {
                return Json(new { success = false, message = "Không tìm thấy giỏ hàng." });
            }

            var item = db.cart_items.FirstOrDefault(ci => ci.id == cart_item_id && ci.cart_id == userCart.id);
            if (item == null)
            {
                return Json(new { success = false, message = "Không tìm thấy món này trong giỏ hàng của bạn." });
            }

            db.cart_item_toppings.RemoveRange(db.cart_item_toppings.Where(t => t.cart_item_id == cart_item_id));
            db.cart_items.Remove(item);
            db.SaveChanges();

            var updatedList = CartService.BuildCartViewModels(db, userCart.id);
            CartService.SyncCartSessionBadge(db, Session, userCart.id);

            decimal subtotal = updatedList.Sum(x => x.LineTotal);
            int totalItems = updatedList.Sum(x => x.Quantity);
            var voucherResult = EvaluateVoucherPreview(Session["CartVoucher"] as string ?? string.Empty, subtotal, updateSession: true);

            return Json(new
            {
                success = true,
                subtotal,
                totalItems,
                isEmpty = !updatedList.Any(),
                voucher = voucherResult
            });
        }

        // POST: /GioHang/ClearCartAjax
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ClearCartAjax()
        {
            var userCart = CartService.GetUserCart(db, Session);
            if (userCart != null)
            {
                var itemsQuery = db.cart_items.Where(ci => ci.cart_id == userCart.id);
                var itemIds = itemsQuery.Select(i => i.id).ToList();

                if (itemIds.Any())
                {
                    db.cart_item_toppings.RemoveRange(db.cart_item_toppings.Where(t => itemIds.Contains(t.cart_item_id)));
                    db.cart_items.RemoveRange(itemsQuery);
                    db.SaveChanges();
                }
            }

            Session.Remove("GioHang");
            Session.Remove("CartVoucher");
            Session.Remove("CartVoucherType");
            Session.Remove("CartVoucherDiscount");

            return Json(new { success = true });
        }

        // POST: /GioHang/ApplyVoucherAjax
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult ApplyVoucherAjax(string code)
        {
            var userCart = CartService.GetOrCreateCart(db, Session);
            decimal subtotal = CartService.BuildCartViewModels(db, userCart.id).Sum(x => x.LineTotal);
            return Json(EvaluateVoucherPreview(code, subtotal, updateSession: true));
        }

        private object EvaluateVoucherPreview(string code, decimal subtotal, bool updateSession)
        {
            string cleanCode = VoucherService.NormalizeVoucherCode(code);
            if (string.IsNullOrEmpty(cleanCode))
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

            int? userId = CartService.GetCurrentUserId(Session);
            string guestKey = userId.HasValue ? null : VoucherService.GetExistingGuestKey(HttpContext);

            var preview = VoucherService.PreviewCartOrCheckoutVoucher(db, userId, guestKey, cleanCode, subtotal);
            if (!preview.IsValid)
            {
                bool cleared = false;
                if (updateSession && string.Equals(Session["CartVoucher"] as string, cleanCode, StringComparison.OrdinalIgnoreCase))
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

            if (updateSession)
            {
                Session["CartVoucher"] = preview.Code;
                Session["CartVoucherType"] = "ITEM";
                Session["CartVoucherDiscount"] = preview.DiscountAmount;
            }

            return new
            {
                success = true,
                code = preview.Code,
                voucherType = "ITEM",
                discount = preview.DiscountAmount,
                finalTotal = preview.TotalAfterDiscount,
                message = $"Đã giảm {preview.DiscountAmount.ToString("N0", ViCulture)} ₫ trực tiếp vào tiền món"
            };
        }

        private ActionResult BuildErrorResult(bool isAjax, string message)
        {
            if (isAjax)
            {
                return Json(new { success = false, message });
            }

            TempData["Error"] = message;
            return RedirectToAction("Index");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
