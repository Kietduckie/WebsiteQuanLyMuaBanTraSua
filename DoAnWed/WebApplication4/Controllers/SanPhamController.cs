using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Mvc;
using WebApplication4.Models;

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
                allProds = CatalogSampleData.GetProducts()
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
            }
            catch
            {
                // Dự phòng trường hợp CSDL chưa kết nối
                allProducts = CatalogSampleData.GetProducts()
                    .Where(p => p.status && p.categories != null && p.categories.status)
                    .ToList();
                allCategories = CatalogSampleData.GetCategories()
                    .Where(c => c.status)
                    .OrderBy(c => c.id)
                    .ToList();
            }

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
                            .ThenByDescending(p => p.is_featured)
                            .ThenBy(p => p.name);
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
                        query = query.OrderByDescending(p => p.is_featured).ThenBy(p => p.name);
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
                TongSoTrang = totalPages
            };

            return View(viewModel);
        }

        // Action nhận tìm kiếm từ Navbar (TV1 / Shared)
        public ActionResult TimKiem(string tuKhoa)
        {
            return RedirectToAction("Index", new { tuKhoa = tuKhoa });
        }

        // GET: SanPham/Details/5 (Chi tiết sản phẩm & Tùy chọn món - Nhiệm vụ TV2 Phần 4)
        public ActionResult Details(int? id)
        {
            if (!id.HasValue)
            {
                return HttpNotFound();
            }

            products product = null;
            List<products> sampleProducts = null;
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
                sampleProducts = CatalogSampleData.GetProducts();
                product = sampleProducts.FirstOrDefault(p => p.id == id.Value);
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
                lienQuan = sampleProducts
                    .Where(p => p.category_id == product.category_id && p.id != product.id)
                    .Take(4).ToList();

                if (lienQuan.Count < 4)
                {
                    var others = sampleProducts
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
                    dsTopping = sampleProducts.Where(p => p.category_id == 4).Select(t => new TuyChonTopping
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

            var viewModel = new ChiTietSanPhamViewModel
            {
                SanPham = product,
                SanPhamLienQuan = lienQuan,
                DanhSachSize = dsSize,
                DanhSachTopping = dsTopping,
                DanhSachDuong = dsDuong,
                DanhSachDa = dsDa
            };

            return View(viewModel);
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
