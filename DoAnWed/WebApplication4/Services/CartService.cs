using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.Script.Serialization;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    public static class CartService
    {
        public static int? GetCurrentUserId(HttpSessionStateBase session)
        {
            if (session == null) return null;

            var tk = session["TaiKhoan"];
            if (tk == null)
            {
                if (session["UserId"] is int uid) return uid;
                return null;
            }

            if (tk is int intId) return intId;

            if (tk is string jsonStr)
            {
                if (int.TryParse(jsonStr, out int parsedId)) return parsedId;
                try
                {
                    var dict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(jsonStr);
                    if (dict != null)
                    {
                        if (dict.ContainsKey("id") && dict["id"] != null) return Convert.ToInt32(dict["id"]);
                        if (dict.ContainsKey("Id") && dict["Id"] != null) return Convert.ToInt32(dict["Id"]);
                        if (dict.ContainsKey("user_id") && dict["user_id"] != null) return Convert.ToInt32(dict["user_id"]);
                    }
                }
                catch { }
                return null;
            }

            var prop = tk.GetType().GetProperty("id")
                    ?? tk.GetType().GetProperty("Id")
                    ?? tk.GetType().GetProperty("user_id");
            return prop != null ? (int?)Convert.ToInt32(prop.GetValue(tk, null)) : null;
        }

        public static bool IsAdmin(HttpSessionStateBase session)
        {
            return session != null
                && session["UserRole"] != null
                && string.Equals(session["UserRole"].ToString(), "admin", StringComparison.OrdinalIgnoreCase);
        }

        public static carts GetUserCart(QuanLyMuaBanTraSuaEntities db, HttpSessionStateBase session)
        {
            int? userId = GetCurrentUserId(session);
            if (userId.HasValue)
            {
                return db.carts.FirstOrDefault(c => c.user_id == userId.Value);
            }

            string sessionKey = session != null ? session["CartSessionKey"] as string : null;
            return !string.IsNullOrEmpty(sessionKey)
                ? db.carts.FirstOrDefault(c => c.session_key == sessionKey)
                : null;
        }

        public static carts GetOrCreateCart(QuanLyMuaBanTraSuaEntities db, HttpSessionStateBase session)
        {
            int? userId = GetCurrentUserId(session);
            carts userCart;

            if (userId.HasValue)
            {
                userCart = db.carts.FirstOrDefault(c => c.user_id == userId.Value);
            }
            else
            {
                string sessionKey = session["CartSessionKey"] as string;
                if (string.IsNullOrEmpty(sessionKey))
                {
                    sessionKey = Guid.NewGuid().ToString("N");
                    session["CartSessionKey"] = sessionKey;
                }
                userCart = db.carts.FirstOrDefault(c => c.session_key == sessionKey);
            }

            if (userCart == null)
            {
                userCart = new carts
                {
                    user_id = userId,
                    session_key = userId.HasValue ? null : (session["CartSessionKey"] as string),
                    created_at = DateTime.Now
                };
                db.carts.Add(userCart);
                db.SaveChanges();
            }

            return userCart;
        }

        public static void SyncCartSessionBadge(QuanLyMuaBanTraSuaEntities db, HttpSessionStateBase session, int? cartId)
        {
            if (session == null) return;
            if (!cartId.HasValue)
            {
                session["GioHang"] = new List<cart_items>();
                return;
            }
            session["GioHang"] = db.cart_items.Where(ci => ci.cart_id == cartId.Value).ToList();
        }

        /// <summary>
        /// Gộp giỏ hàng tạm (theo CartSessionKey) vào giỏ của tài khoản khi đăng nhập thành công
        /// để khách không bị mất món đã chọn trước khi đăng nhập.
        /// </summary>
        public static void MergeGuestCartOnLogin(QuanLyMuaBanTraSuaEntities db, HttpSessionStateBase session, int userId)
        {
            if (db == null || session == null) return;

            string sessionKey = session["CartSessionKey"] as string;
            carts userCart = db.carts.FirstOrDefault(c => c.user_id == userId);

            if (!string.IsNullOrEmpty(sessionKey))
            {
                var guestCart = db.carts.FirstOrDefault(c => c.session_key == sessionKey && c.user_id == null);
                if (guestCart != null)
                {
                    if (userCart == null)
                    {
                        guestCart.user_id = userId;
                        guestCart.session_key = null;
                        db.SaveChanges();
                        userCart = guestCart;
                    }
                    else
                    {
                        var guestItems = db.cart_items.Where(ci => ci.cart_id == guestCart.id).ToList();
                        foreach (var gItem in guestItems)
                        {
                            var gToppings = db.cart_item_toppings
                                .Where(t => t.cart_item_id == gItem.id)
                                .OrderBy(t => t.topping_id)
                                .Select(t => new { t.topping_id, t.quantity })
                                .ToList();

                            string cleanNote = gItem.note ?? string.Empty;

                            var matchingTarget = db.cart_items
                                .Where(ci => ci.cart_id == userCart.id
                                          && ci.product_id == gItem.product_id
                                          && ci.product_size_id == gItem.product_size_id
                                          && ci.sugar_level == gItem.sugar_level
                                          && ci.ice_level == gItem.ice_level
                                          && (ci.note ?? "") == cleanNote)
                                .AsEnumerable()
                                .FirstOrDefault(ci =>
                                {
                                    var tList = db.cart_item_toppings
                                        .Where(t => t.cart_item_id == ci.id)
                                        .OrderBy(t => t.topping_id)
                                        .Select(t => new { t.topping_id, t.quantity })
                                        .ToList();
                                    return tList.SequenceEqual(gToppings);
                                });

                            if (matchingTarget != null)
                            {
                                // Cap the merged quantity at 99 to respect the per-item cart cap.
                                matchingTarget.quantity = Math.Min(99, matchingTarget.quantity + gItem.quantity);
                                db.cart_item_toppings.RemoveRange(db.cart_item_toppings.Where(t => t.cart_item_id == gItem.id));
                                db.cart_items.Remove(gItem);
                            }
                            else
                            {
                                // Transfer guest item, capping quantity at 99.
                                gItem.quantity = Math.Min(99, gItem.quantity);
                                gItem.cart_id = userCart.id;
                            }
                        }

                        db.carts.Remove(guestCart);
                        db.SaveChanges();
                    }
                }

                session.Remove("CartSessionKey");
            }

            SyncCartSessionBadge(db, session, userCart != null ? (int?)userCart.id : null);
        }

        public static List<GioHang> BuildCartViewModels(QuanLyMuaBanTraSuaEntities db, int cartId, DateTime? thoiDiemTinhGiaUtc = null)
        {
            var query = from ci in db.cart_items
                        where ci.cart_id == cartId
                        join p in db.products on ci.product_id equals p.id into prodGroup
                        from prod in prodGroup.DefaultIfEmpty()
                        join s in db.product_sizes on ci.product_size_id equals s.id into sizeGroup
                        from size in sizeGroup.DefaultIfEmpty()
                        select new
                        {
                            Item = ci,
                            Product = prod,
                            Size = size,
                            Toppings = (from cit in db.cart_item_toppings
                                        where cit.cart_item_id == ci.id
                                        join t in db.toppings on cit.topping_id equals t.id
                                        select new
                                        {
                                            t.id,
                                            t.name,
                                            t.price,
                                            cit.quantity
                                        }).ToList()
                        };

            var uuDai = StorefrontService.LayUuDaiDangChay(db, thoiDiemTinhGiaUtc ?? DateTime.UtcNow);
            return query.AsEnumerable().Select(x => new GioHang
            {
                CartItemId = x.Item.id,
                ProductId = x.Item.product_id,
                ProductName = x.Product != null ? x.Product.name : "Sản phẩm",
                ProductImage = x.Product != null ? x.Product.image : null,
                ProductSizeId = x.Item.product_size_id,
                SizeName = x.Size != null ? x.Size.size_name : "M",
                BasePrice = x.Product != null ? StorefrontService.LayGiaMon(uuDai, x.Item.product_id, x.Product.price) : 0m,
                ExtraPrice = x.Size != null ? x.Size.extra_price : 0m,
                Quantity = x.Item.quantity,
                SugarLevel = x.Item.sugar_level,
                IceLevel = x.Item.ice_level,
                Note = x.Item.note,
                ToppingNames = x.Toppings
                    .Select(t => t.quantity > 1 ? $"{t.name} (x{t.quantity})" : t.name)
                    .ToList(),
                ToppingsTotalPerCup = x.Toppings.Sum(t => t.price * t.quantity)
            }).ToList();
        }

        public static List<promotions> GetActivePromotions(QuanLyMuaBanTraSuaEntities db)
        {
            DateTime today = DateTime.Today;
            DateTime tomorrow = today.AddDays(1);
            return db.promotions
                .Where(p => p.status
                         && p.start_date < tomorrow
                         && p.end_date >= today
                         && (!p.usage_limit.HasValue || p.used_count < p.usage_limit.Value))
                .OrderBy(p => p.min_order_amount)
                .ThenBy(p => p.code)
                .ToList();
        }
    }
}
