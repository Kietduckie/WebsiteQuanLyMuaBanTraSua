using System;
using System.Data.Entity;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public class SanPhamAdminController : AdminBaseController
    {
        // GET: SanPhamAdmin
        public ActionResult Index(string tuKhoa, int? maLoai, string trangThai)
        {
            var query = db.products.Include(p => p.categories).AsQueryable();

            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.Trim().ToLowerInvariant();
                int id;
                bool hasId = int.TryParse(kw.TrimStart('#'), out id);
                // Nhận giá thập phân và cách viết giá theo định dạng đang hiển thị.
                string priceText = kw.EndsWith("₫") || kw.EndsWith("đ") ? kw.Substring(0, kw.Length - 1).Trim() : kw;
                decimal price, localPrice;
                bool hasPrice = FlexibleDecimalModelBinder.TryParseFlexibleDecimal(priceText, out price);
                bool hasLocalPrice = decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.GetCultureInfo("vi-VN"), out localPrice);
                query = query.Where(p => (hasId && p.id == id) || (hasPrice && p.price == price) ||
                                         (hasLocalPrice && p.price == localPrice) || p.name.ToLower().Contains(kw) ||
                                         (p.categories != null && p.categories.name.ToLower().Contains(kw)) ||
                                         (p.description != null && p.description.ToLower().Contains(kw)));
            }

            if (maLoai.HasValue && maLoai.Value > 0)
            {
                query = query.Where(p => p.category_id == maLoai.Value);
            }

            if (trangThai == "dang-ban")
            {
                query = query.Where(p => p.status);
            }
            else if (trangThai == "ngung-ban")
            {
                query = query.Where(p => !p.status);
            }

            var vm = new SanPhamAdminIndexViewModel
            {
                DanhSachSanPham = query.OrderByDescending(p => p.id).ToList(),
                DanhMuc = db.categories.OrderBy(c => c.id).ToList(),
                TuKhoa = tuKhoa,
                MaLoai = maLoai,
                TrangThai = trangThai
            };

            return View(vm);
        }

        // GET: SanPhamAdmin/Create
        [HttpGet]
        public ActionResult Create()
        {
            var vm = new SanPhamAdminFormViewModel
            {
                status = true,
                is_featured = false
            };
            LoadCategoryDropdown(null, includeInactiveId: null);
            return View(vm);
        }

        // POST: SanPhamAdmin/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(SanPhamAdminFormViewModel model)
        {
            ValidateProductModel(model, existingCategoryId: null);

            string savedImagePath = null;
            if (ModelState.IsValid && model.ImageFile != null && model.ImageFile.ContentLength > 0)
            {
                if (!ProductImageHelper.TrySaveUploadedImage(model.ImageFile, Server, model.name, out savedImagePath, out string imageError))
                {
                    ModelState.AddModelError("ImageFile", imageError);
                }
            }

            if (ModelState.IsValid)
            {
                var entity = new products
                {
                    category_id = model.category_id,
                    name = model.name.Trim(),
                    price = model.price,
                    image = savedImagePath,
                    description = string.IsNullOrWhiteSpace(model.description) ? null : model.description.Trim(),
                    status = model.status,
                    is_featured = model.is_featured
                };

                db.products.Add(entity);
                db.SaveChanges();

                // Đảm bảo sản phẩm mới có sẵn size mặc định trong product_sizes để thêm được vào giỏ
                if (entity.category_id != 4)
                {
                    db.product_sizes.Add(new product_sizes
                    {
                        product_id = entity.id,
                        size_name = "M",
                        extra_price = 0m,
                        status = true
                    });
                    db.product_sizes.Add(new product_sizes
                    {
                        product_id = entity.id,
                        size_name = "L",
                        extra_price = 5000m,
                        status = true
                    });
                    db.SaveChanges();
                }

                TempData["SuccessMessage"] = $"Đã thêm sản phẩm \"{entity.name}\" thành công!";
                return RedirectToAction("Index");
            }

            LoadCategoryDropdown(model.category_id, includeInactiveId: null);
            return View(model);
        }

        // GET: SanPhamAdmin/Edit/5
        [HttpGet]
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var entity = db.products.Find(id);
            if (entity == null) return HttpNotFound();

            var vm = new SanPhamAdminFormViewModel
            {
                id = entity.id,
                category_id = entity.category_id,
                name = entity.name,
                price = entity.price,
                current_image = entity.image,
                description = entity.description,
                status = entity.status,
                is_featured = entity.is_featured
            };

            LoadCategoryDropdown(entity.category_id, includeInactiveId: entity.category_id);
            return View(vm);
        }

        // POST: SanPhamAdmin/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(SanPhamAdminFormViewModel model)
        {
            var entity = db.products.Find(model.id);
            if (entity == null) return HttpNotFound();

            model.current_image = entity.image;
            ValidateProductModel(model, existingCategoryId: entity.category_id);

            string savedImagePath = entity.image;
            if (ModelState.IsValid && model.ImageFile != null && model.ImageFile.ContentLength > 0)
            {
                if (!ProductImageHelper.TrySaveUploadedImage(model.ImageFile, Server, model.name, out savedImagePath, out string imageError))
                {
                    ModelState.AddModelError("ImageFile", imageError);
                }
            }

            if (ModelState.IsValid)
            {
                entity.category_id = model.category_id;
                entity.name = model.name.Trim();
                entity.price = model.price;
                entity.image = savedImagePath;
                entity.description = string.IsNullOrWhiteSpace(model.description) ? null : model.description.Trim();
                entity.status = model.status;
                entity.is_featured = model.is_featured;

                db.SaveChanges();

                TempData["SuccessMessage"] = $"Đã cập nhật sản phẩm \"{entity.name}\" thành công!";
                return RedirectToAction("Index");
            }

            LoadCategoryDropdown(model.category_id, includeInactiveId: entity.category_id);
            return View(model);
        }

        // POST: SanPhamAdmin/ToggleStatus/5 (Ẩn mềm / Mở bán lại)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var entity = db.products.Find(id);
            if (entity == null) return HttpNotFound();

            entity.status = !entity.status;
            db.SaveChanges();

            TempData["SuccessMessage"] = entity.status
                ? $"Đã mở bán lại sản phẩm \"{entity.name}\"."
                : $"Đã ẩn (ngừng bán) sản phẩm \"{entity.name}\". Các đơn hàng và giỏ hàng cũ vẫn được giữ nguyên.";

            return RedirectToAction("Index");
        }

        private void ValidateProductModel(SanPhamAdminFormViewModel model, int? existingCategoryId)
        {
            var cat = db.categories.FirstOrDefault(c => c.id == model.category_id);
            if (cat == null || (!cat.status && existingCategoryId != model.category_id))
            {
                ModelState.AddModelError("category_id", "Danh mục được chọn không tồn tại hoặc đã ngừng hiển thị.");
            }

            if (string.IsNullOrWhiteSpace(model.name))
            {
                ModelState.AddModelError("name", "Tên sản phẩm không được để trống.");
            }
            else if (model.name.Trim().Length > 150)
            {
                ModelState.AddModelError("name", "Tên sản phẩm tối đa 150 ký tự.");
            }

            if (!string.IsNullOrWhiteSpace(model.description) && model.description.Trim().Length > 500)
            {
                ModelState.AddModelError("description", "Mô tả sản phẩm tối đa 500 ký tự.");
            }

            if (model.price < 0)
            {
                ModelState.AddModelError("price", "Giá sản phẩm không được âm.");
            }
            else if (model.price > 9999999999.99m)
            {
                ModelState.AddModelError("price", "Giá sản phẩm vượt quá giới hạn lưu trữ (DECIMAL(12,2)).");
            }
        }

        private void LoadCategoryDropdown(int? selectedId, int? includeInactiveId)
        {
            var cats = db.categories
                .Where(c => c.status || (includeInactiveId.HasValue && c.id == includeInactiveId.Value))
                .OrderBy(c => c.name)
                .ToList();

            ViewBag.CategoryList = new SelectList(cats, "id", "name", selectedId);
        }
    }
}
