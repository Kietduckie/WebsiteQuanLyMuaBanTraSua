using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Mvc;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class SanPhamController : Controller
    {
        private QuanLyMuaBanTraSuaEntities db = new QuanLyMuaBanTraSuaEntities();

        // ----------------------------------------------------------------
        // Helpers: accent/case-insensitive (including đ/d) multi-token matcher
        // ----------------------------------------------------------------
        private static string NormalizeSearchText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var sb = new StringBuilder(text.Length);
            foreach (char c in text.Normalize(NormalizationForm.FormD))
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }

            return sb.ToString()
                .Normalize(NormalizationForm.FormC)
                .Replace('đ', 'd')
                .Replace('Đ', 'D')
                .ToLowerInvariant()
                .Trim();
        }

        private static string[] TokenizeSearchQuery(string query)
        {
            string normalized = NormalizeSearchText(query);
            if (string.IsNullOrEmpty(normalized))
                return new string[0];

            return normalized.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool IsProductMatch(products product, string[] tokens)
        {
            if (product == null || !product.status || product.categories == null || !product.categories.status)
                return false;

            if (tokens == null || tokens.Length == 0)
                return true;

            string searchable = string.Concat(
                NormalizeSearchText(product.name), " ",
                NormalizeSearchText(product.categories.name), " ",
                NormalizeSearchText(product.description)
            );

            foreach (string token in tokens)
            {
                if (!searchable.Contains(token))
                    return false;
            }

            return true;
        }

        // ----------------------------------------------------------------
        // GET: SanPham/SearchTypeahead?q=tra+sua
        // Returns max 5 active products in active categories as JSON
        // for the navbar typeahead. Click goes to Index with highlight=id.
        // ----------------------------------------------------------------
        [HttpGet]
        public JsonResult SearchTypeahead(string q)
        {
            string trimmedQuery = (q ?? string.Empty).Trim();
            string[] tokens = TokenizeSearchQuery(trimmedQuery);
            if (tokens.Length == 0)
                return Json(new { results = new object[0] }, JsonRequestBehavior.AllowGet);

            List<products> allProds;

            try
            {
                allProds = db.products
                    .Include(p => p.categories)
                    .Where(p => p.status && p.categories != null && p.categories.status)
                    .ToList();
            }
            catch
            {
                allProds = GetMockProducts()
                    .Where(p => p.status && p.categories != null && p.categories.status)
                    .ToList();
            }

            string normalizedQuery = NormalizeSearchText(trimmedQuery);
            var matches = allProds
                .Where(p => IsProductMatch(p, tokens))
                .OrderByDescending(p => NormalizeSearchText(p.name).Contains(normalizedQuery))
                .ThenByDescending(p => tokens.All(t => NormalizeSearchText(p.name).Contains(t)))
                .ThenByDescending(p => p.is_featured)
                .ThenByDescending(p => p.id)
                .Take(5)
                .Select(p => new
                {
                    id    = p.id,
                    name  = p.name,
                    price = p.price.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫",
                    cat   = p.categories != null ? p.categories.name : "",
                    url   = Url.Action("Index", "SanPham", new { tuKhoa = trimmedQuery, highlight = p.id })
                })
                .ToList();

            return Json(new { results = matches }, JsonRequestBehavior.AllowGet);
        }

        // GET: SanPham (Danh sách & Bộ lọc sản phẩm - Nhiệm vụ TV2 Phần 3)
        public ActionResult Index(int? maLoai, string tuKhoa, string sort, string mucGia, int? highlight, int page = 1)
        {
            int pageSize = 12; // Hiển thị 12 món / trang (3 hàng x 4 cột)
            if (page < 1) page = 1;

            List<products> allProducts;
            List<categories> allCategories;
            bool dbAvailable = false;

            var mockProds = GetMockProducts();
            var mockCats = GetMockCategories();

            try
            {
                // Khi kết nối CSDL thành công, chỉ lấy dữ liệu thật (không trộn sản phẩm mẫu)
                allProducts = db.products
                    .Include(p => p.categories)
                    .Where(p => p.status && p.categories != null && p.categories.status)
                    .ToList();
                allCategories = db.categories
                    .Where(c => c.status)
                    .OrderBy(c => c.id)
                    .ToList();
                dbAvailable = true;
            }
            catch
            {
                // Dự phòng trường hợp CSDL chưa kết nối
                allProducts = mockProds
                    .Where(p => p.status && p.categories != null && p.categories.status)
                    .ToList();
                allCategories = mockCats
                    .Where(c => c.status)
                    .OrderBy(c => c.id)
                    .ToList();
            }

            var statsMap = dbAvailable
                ? ProductReviewService.GetProductStatsMap(db, allProducts.Select(p => p.id))
                : new Dictionary<int, ProductSocialStats>();

            IEnumerable<products> query = allProducts;

            // 1. Lọc theo Danh mục (maLoai)
            string tenLoaiHienTai = "Tất Cả Sản Phẩm";
            if (maLoai.HasValue && maLoai.Value > 0)
            {
                query = query.Where(p => p.category_id == maLoai.Value);
                var cat = allCategories.FirstOrDefault(c => c.id == maLoai.Value);
                if (cat != null)
                {
                    tenLoaiHienTai = cat.name;
                }
            }

            // 2. Tìm kiếm theo Từ khóa (tuKhoa) và mở rộng sản phẩm liên quan khi có highlight
            products highlightedProduct = null;
            if (highlight.HasValue && highlight.Value > 0)
            {
                highlightedProduct = allProducts.FirstOrDefault(p => p.id == highlight.Value);
            }

            string[] searchTokens = TokenizeSearchQuery(tuKhoa);
            bool hasSearch = searchTokens.Length > 0;

            if (highlightedProduct != null)
            {
                query = query.Where(p =>
                    p.id == highlightedProduct.id ||
                    p.category_id == highlightedProduct.category_id ||
                    (hasSearch && IsProductMatch(p, searchTokens)));
            }
            else if (hasSearch)
            {
                query = query.Where(p => IsProductMatch(p, searchTokens));
            }

            // 3. Lọc theo Mức giá (mucGia)
            if (!string.IsNullOrWhiteSpace(mucGia))
            {
                switch (mucGia.Trim().ToLowerInvariant())
                {
                    case "duoi30":
                        query = query.Where(p => p.price < 30000);
                        break;
                    case "30den50":
                        query = query.Where(p => p.price >= 30000 && p.price <= 50000);
                        break;
                    case "tren50":
                        query = query.Where(p => p.price > 50000);
                        break;
                }
            }

            // 4. Sắp xếp (sort) & ghim highlight lên đầu trước khi phân trang
            if (highlightedProduct != null)
            {
                switch (sort)
                {
                    case "gia-tang":
                        query = query
                            .OrderByDescending(p => p.id == highlightedProduct.id)
                            .ThenBy(p => p.price)
                            .ThenByDescending(p => p.id);
                        break;
                    case "gia-giam":
                        query = query
                            .OrderByDescending(p => p.id == highlightedProduct.id)
                            .ThenByDescending(p => p.price)
                            .ThenByDescending(p => p.id);
                        break;
                    case "banchay":
                        query = query
                            .OrderByDescending(p => p.id == highlightedProduct.id)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.SoldCount : 0)
                            .ThenByDescending(p => p.is_featured)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.AverageRating : 0)
                            .ThenBy(p => p.name);
                        break;
                    case "danh-gia-cao":
                        query = query
                            .OrderByDescending(p => p.id == highlightedProduct.id)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.AverageRating : 0)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.ReviewCount : 0)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.SoldCount : 0)
                            .ThenByDescending(p => p.id);
                        break;
                    case "moi-nhat":
                    default:
                        query = query
                            .OrderByDescending(p => p.id == highlightedProduct.id)
                            .ThenByDescending(p => hasSearch && p.category_id == highlightedProduct.category_id && IsProductMatch(p, searchTokens))
                            .ThenByDescending(p => hasSearch && IsProductMatch(p, searchTokens))
                            .ThenByDescending(p => p.category_id == highlightedProduct.category_id)
                            .ThenByDescending(p => p.id);
                        break;
                }
            }
            else
            {
                switch (sort)
                {
                    case "gia-tang":
                        query = query.OrderBy(p => p.price);
                        break;
                    case "gia-giam":
                        query = query.OrderByDescending(p => p.price);
                        break;
                    case "banchay":
                        query = query
                            .OrderByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.SoldCount : 0)
                            .ThenByDescending(p => p.is_featured)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.AverageRating : 0)
                            .ThenBy(p => p.name);
                        break;
                    case "danh-gia-cao":
                        query = query
                            .OrderByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.AverageRating : 0)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.ReviewCount : 0)
                            .ThenByDescending(p => statsMap.TryGetValue(p.id, out var st) ? st.SoldCount : 0)
                            .ThenByDescending(p => p.id);
                        break;
                    case "moi-nhat":
                    default:
                        query = query.OrderByDescending(p => p.id);
                        break;
                }
            }

            // 5. Phân trang sau khi đã sắp xếp và ghim highlight
            List<products> orderedList = query.ToList();
            int totalItems = orderedList.Count;
            int totalPages = (int)Math.Ceiling((double)totalItems / pageSize);
            if (totalPages == 0) totalPages = 1;
            if (page > totalPages) page = totalPages;

            List<products> pagedList = orderedList
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var viewModel = new DanhSachSanPhamViewModel
            {
                DanhSachSanPham = pagedList,
                DanhMuc = allCategories,
                MaLoaiHienTai = maLoai,
                TenLoaiHienTai = tenLoaiHienTai,
                TuKhoa = tuKhoa,
                Sort = sort ?? "moi-nhat",
                MucGia = mucGia,
                TongSoSanPham = totalItems,
                TrangHienTai = page,
                TongSoTrang = totalPages,
                ProductStats = statsMap
            };

            return View(viewModel);
        }

        // Action nhận tìm kiếm từ Navbar (TV1 / Shared)
        public ActionResult TimKiem(string tuKhoa)
        {
            return RedirectToAction("Index", new { tuKhoa = tuKhoa });
        }

        // GET: SanPham/Details/5 (Chi tiết sản phẩm & Tùy chọn món - Nhiệm vụ TV2 Phần 4)
        public ActionResult Details(int? id, int? star = null)
        {
            if (!id.HasValue)
            {
                return HttpNotFound();
            }

            products product = null;
            bool dbAvailable = false;
            try
            {
                product = db.products
                    .Include(p => p.categories)
                    .FirstOrDefault(p => p.id == id.Value && p.status && p.categories.status);
                dbAvailable = true;
            }
            catch
            {
                dbAvailable = false;
            }

            if (dbAvailable)
            {
                // ID không tồn tại hoặc đã bị ẩn khi DB hoạt động -> trả 404
                if (product == null)
                {
                    return HttpNotFound();
                }
            }
            else
            {
                product = GetMockProducts().FirstOrDefault(p => p.id == id.Value);
                if (product == null)
                {
                    return HttpNotFound();
                }
            }

            // 1. Sản phẩm liên quan (cùng danh mục, chỉ lấy món đang bán)
            List<products> lienQuan = new List<products>();
            if (dbAvailable)
            {
                lienQuan = db.products.Include(p => p.categories)
                    .Where(p => p.category_id == product.category_id && p.id != product.id && p.status && p.categories.status)
                    .OrderByDescending(p => p.id)
                    .Take(4)
                    .ToList();
            }
            else
            {
                lienQuan = GetMockProducts()
                    .Where(p => p.category_id == product.category_id && p.id != product.id)
                    .Take(4).ToList();

                if (lienQuan.Count < 4)
                {
                    var others = GetMockProducts()
                        .Where(p => p.id != product.id && !lienQuan.Any(l => l.id == p.id))
                        .Take(4 - lienQuan.Count)
                        .ToList();
                    lienQuan.AddRange(others);
                }
            }

            // 2. Danh sách Size lấy từ bảng product_sizes
            var dsSize = new List<TuyChonSize>();
            if (dbAvailable)
            {
                var dbSizes = db.product_sizes
                    .Where(s => s.product_id == product.id && s.status)
                    .OrderBy(s => s.extra_price)
                    .ThenBy(s => s.id)
                    .ToList();

                if (!dbSizes.Any() && product.category_id != 4)
                {
                    var sizeM = new product_sizes { product_id = product.id, size_name = "M", extra_price = 0m, status = true };
                    var sizeL = new product_sizes { product_id = product.id, size_name = "L", extra_price = 5000m, status = true };
                    db.product_sizes.Add(sizeM);
                    db.product_sizes.Add(sizeL);
                    db.SaveChanges();
                    dbSizes = new List<product_sizes> { sizeM, sizeL };
                }

                for (int i = 0; i < dbSizes.Count; i++)
                {
                    var s = dbSizes[i];
                    string label = s.size_name == "M"
                        ? "Size Vừa (M)"
                        : (s.size_name == "L" ? "Size Lớn (L)" : "Size " + s.size_name);
                    dsSize.Add(new TuyChonSize
                    {
                        Id = s.id,
                        MaSize = s.size_name,
                        TenSize = label,
                        GiaCongThem = s.extra_price,
                        MacDinh = (i == 0)
                    });
                }
            }
            else if (product.category_id != 4)
            {
                dsSize.Add(new TuyChonSize { Id = 1, MaSize = "M", TenSize = "Size Vừa (M)", GiaCongThem = 0, MacDinh = true });
                dsSize.Add(new TuyChonSize { Id = 2, MaSize = "L", TenSize = "Size Lớn (L)", GiaCongThem = 6000, MacDinh = false });
            }

            // 3. Danh sách Topping lấy trực tiếp từ bảng toppings (vì cart_item_toppings FK tới toppings.id)
            var dsTopping = new List<TuyChonTopping>();
            if (product.category_id != 4)
            {
                if (dbAvailable)
                {
                    dsTopping = db.toppings
                        .Where(t => t.status)
                        .OrderBy(t => t.id)
                        .Select(t => new TuyChonTopping
                        {
                            Id = t.id,
                            TenTopping = t.name,
                            Gia = t.price,
                            HinhAnh = t.image
                        })
                        .ToList();
                }
                else
                {
                    dsTopping = GetMockProducts().Where(p => p.category_id == 4).Select(t => new TuyChonTopping
                    {
                        Id = t.id,
                        TenTopping = t.name,
                        Gia = t.price,
                        HinhAnh = t.image
                    }).ToList();
                }
            }

            // 4. Danh sách Đường và Đá
            var dsDuong = new List<string> { "100% đường (Chuẩn)", "70% đường", "50% đường", "30% đường", "Không đường (0%)" };
            var dsDa = new List<string> { "100% đá (Chuẩn)", "70% đá", "50% đá", "Không đá (0%)", "Để đá riêng" };

            int? currentUserId = CartService.GetCurrentUserId(Session);
            bool isAdmin = CartService.IsAdmin(Session);

            var reviewSummary = dbAvailable
                ? ProductReviewService.GetProductReviewSummary(db, product.id, currentUserId, isAdmin, star)
                : new ProductReviewSummaryViewModel
                {
                    ProductId = product.id,
                    IsLoggedIn = currentUserId.HasValue && currentUserId.Value > 0,
                    CanDeleteAny = isAdmin,
                    SelectedStarFilter = star
                };

            var relatedStats = dbAvailable
                ? ProductReviewService.GetProductStatsMap(db, lienQuan.Select(p => p.id))
                : new Dictionary<int, ProductSocialStats>();

            var viewModel = new ChiTietSanPhamViewModel
            {
                SanPham = product,
                SanPhamLienQuan = lienQuan,
                DanhSachSize = dsSize,
                DanhSachTopping = dsTopping,
                DanhSachDuong = dsDuong,
                DanhSachDa = dsDa,
                ReviewSummary = reviewSummary,
                RelatedProductStats = relatedStats
            };

            return View(viewModel);
        }

        // GET: SanPham/GetReviews?product_id=5&star=5
        [HttpGet]
        public JsonResult GetReviews(int product_id, int? star = null)
        {
            int? currentUserId = CartService.GetCurrentUserId(Session);
            bool isAdmin = CartService.IsAdmin(Session);
            var summary = ProductReviewService.GetProductReviewSummary(db, product_id, currentUserId, isAdmin, star);
            return Json(new { success = true, summary = summary }, JsonRequestBehavior.AllowGet);
        }

        // POST: SanPham/SubmitReview
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult SubmitReview(int product_id, int rating, string comment, int? starFilter = null)
        {
            int? currentUserId = CartService.GetCurrentUserId(Session);
            if (!currentUserId.HasValue || currentUserId.Value <= 0)
            {
                return Json(new
                {
                    success = false,
                    requireLogin = true,
                    loginUrl = Url.Action("DangNhap", "NguoiDung", new { returnUrl = Url.Action("Details", "SanPham", new { id = product_id }) }),
                    message = "Vui lòng đăng nhập để gửi đánh giá sản phẩm."
                });
            }

            var result = ProductReviewService.SubmitReview(db, product_id, currentUserId.Value, rating, comment);
            if (!result.Success)
            {
                return Json(new { success = false, message = result.Message });
            }

            bool isAdmin = CartService.IsAdmin(Session);
            var summary = ProductReviewService.GetProductReviewSummary(db, product_id, currentUserId, isAdmin, starFilter);
            return Json(new
            {
                success = true,
                message = result.Message,
                isUpdated = result.IsUpdated,
                summary = summary
            });
        }

        // POST: SanPham/DeleteReview
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult DeleteReview(int review_id, int product_id, int? starFilter = null)
        {
            int? currentUserId = CartService.GetCurrentUserId(Session);
            if (!currentUserId.HasValue || currentUserId.Value <= 0)
            {
                return Json(new { success = false, message = "Vui lòng đăng nhập để thực hiện thao tác này." });
            }

            bool isAdmin = CartService.IsAdmin(Session);
            var result = ProductReviewService.DeleteReview(db, review_id, currentUserId.Value, isAdmin);
            if (!result.Success)
            {
                return Json(new { success = false, message = result.Message });
            }

            var summary = ProductReviewService.GetProductReviewSummary(db, product_id, currentUserId, isAdmin, starFilter);
            return Json(new
            {
                success = true,
                message = result.Message,
                summary = summary
            });
        }

        // Dữ liệu mẫu dự phòng đồng bộ 22 món khớp với thư mục Images
        private List<categories> GetMockCategories()
        {
            return new List<categories>
            {
                new categories { id = 1, name = "Trà sữa", description = "Các loại trà sữa thơm béo chuẩn vị", status = true },
                new categories { id = 2, name = "Trà trái cây", description = "Trà trái cây tươi mát thanh nhiệt", status = true },
                new categories { id = 3, name = "Cà phê", description = "Cà phê đậm vị truyền thống và hiện đại", status = true },
                new categories { id = 4, name = "Topping thêm", description = "Topping dẻo dai béo ngậy nấu mới mỗi ngày", status = true }
            };
        }

        private List<products> GetMockProducts()
        {
            var cats = GetMockCategories();
            var cat1 = cats[0];
            var cat2 = cats[1];
            var cat3 = cats[2];
            var cat4 = cats[3];

            return new List<products>
            {
                // Trà sữa (Cat 1)
                new products { id = 1, name = "Trà sữa truyền thống", price = 30000, image = "TraSuaTruyenThong.jpg", description = "Trà sữa thơm béo chuẩn vị truyền thống pha từ hồng trà nguyên lá.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 2, name = "Trà sữa Matcha", price = 35000, image = "TraSuaMatCha.jpg", description = "Matcha Nhật Bản thơm dịu ngọt mát đậm đà tinh túy trà xanh.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 3, name = "Trà sữa Ô Long Nướng", price = 39000, image = "TraSuaOLongNuong.jpg", description = "Vị trà ô long nướng thơm lừng kết hợp cốt sữa đậm đà ngậy béo.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 4, name = "Trà sữa trân châu đường đen", price = 38000, image = "TraSuaTranChauDuongDen.jpg", description = "Trà sữa béo ngậy kèm trân châu nấu đường đen dẻo bùi chuẩn vị Đài Loan.", is_featured = true, status = true, category_id = 1, categories = cat1 },
                new products { id = 5, name = "Trà sữa khoai môn", price = 35000, image = "TraSuaKhoaiMon.jpg", description = "Hương khoai môn bùi bùi thơm ngon khó cưỡng màu tím dịu mắt.", is_featured = false, status = true, category_id = 1, categories = cat1 },
                new products { id = 6, name = "Trà sữa Thái xanh", price = 32000, image = "TraSuaThaiXanh.jpg", description = "Trà thái xanh thanh mát thơm nồng hương hoa hồi thảo mộc.", is_featured = false, status = true, category_id = 1, categories = cat1 },
                new products { id = 7, name = "Trà sữa Socola", price = 36000, image = "TraSuaSocola.jpg", description = "Socola Bỉ nguyên chất đậm đà hòa quyện trà sữa ngọt ngào khó quên.", is_featured = false, status = true, category_id = 1, categories = cat1 },

                // Trà trái cây (Cat 2)
                new products { id = 8, name = "Trà đào cam sả", price = 32000, image = "TraDaoCamSa.jpg", description = "Trà đào thanh mát miếng đào giòn sần sật hương cam sả thơm nồng.", is_featured = true, status = true, category_id = 2, categories = cat2 },
                new products { id = 9, name = "Trà vải thanh mát", price = 30000, image = "TraVaiThanhMat.jpg", description = "Trà vải ngọt thanh dịu mát cho ngày hè tràn đầy năng lượng.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 10, name = "Trà xoài nhiệt đới", price = 35000, image = "TraXoai.jpg", description = "Trà xoài thơm lừng hòa quyện cùng cốt trà lài thanh khiết sảng khoái.", is_featured = true, status = true, category_id = 2, categories = cat2 },
                new products { id = 11, name = "Trà chanh dây tươi", price = 30000, image = "TraChanhDay.jpg", description = "Vị chua ngọt sảng khoái đánh tan cơn khát ngày nắng nóng.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 12, name = "Trà ổi hồng", price = 34000, image = "TraOiHong.jpg", description = "Hương ổi hồng ngọt dịu thơm ngát màu sắc bắt mắt tươi trẻ.", is_featured = false, status = true, category_id = 2, categories = cat2 },
                new products { id = 13, name = "Trà dâu tây tươi", price = 35000, image = "TraDau.jpg", description = "Dâu tây tươi mọng nước chua chua ngọt ngọt tràn đầy vitamin C.", is_featured = true, status = true, category_id = 2, categories = cat2 },

                // Cà phê (Cat 3)
                new products { id = 14, name = "Cà phê sữa đá", price = 28000, image = "CaPheSuaDa.jpg", description = "Cà phê Robusta Đắk Lắk đậm vị hòa quyện sữa đặc béo ngậy.", is_featured = true, status = true, category_id = 3, categories = cat3 },
                new products { id = 15, name = "Cà phê đen đá", price = 25000, image = "CaPheDen.jpg", description = "Đậm đà hương vị cà phê phin truyền thống cho buổi sáng tỉnh táo.", is_featured = false, status = true, category_id = 3, categories = cat3 },
                new products { id = 16, name = "Bạc xỉu 3 tầng", price = 29000, image = "BacXiu.jpg", description = "Vị ngọt béo từ sữa hòa quyện chút đắng cà phê hài hòa tinh tế.", is_featured = true, status = true, category_id = 3, categories = cat3 },
                new products { id = 17, name = "Cà phê muối", price = 32000, image = "CaPheMuoi.jpg", description = "Lớp kem muối béo mặn hòa tan cà phê đậm đà thơm béo độc đáo.", is_featured = false, status = true, category_id = 3, categories = cat3 },

                // Topping (Cat 4)
                new products { id = 18, name = "Trân châu đen dẻo", price = 8000, image = "TranChauDen.jpg", description = "Trân châu truyền thống dai dai dẻo dẻo thơm mùi mật ong.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 19, name = "Trân châu trắng giòn", price = 10000, image = "TranChauTrang.jpg", description = "Trân châu trắng giòn sần sật vui miệng vị ngọt dịu nhẹ.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 20, name = "Pudding trứng", price = 10000, image = "puudingTrung.jpg", description = "Pudding mềm mịn béo ngậy tan ngay đầu lưỡi chuẩn vị bánh flan.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 21, name = "Thạch trái cây", price = 8000, image = "ThachTraiCay.jpg", description = "Thạch thanh mát nhiều hương vị trái cây giòn dai thơm lừng.", is_featured = false, status = true, category_id = 4, categories = cat4 },
                new products { id = 22, name = "Kem Cheese Macchiato", price = 12000, image = "KemChesse.jpg", description = "Lớp kem phô mai béo mặn sánh mịn phủ trên ly trà béo ngậy khó cưỡng.", is_featured = false, status = true, category_id = 4, categories = cat4 }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && db != null)
            {
                db.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
