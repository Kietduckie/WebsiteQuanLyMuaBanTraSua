using System;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Web;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;

namespace WebApplication4.Controllers
{
    public class ToppingAdminController : AdminBaseController
    {
        // Mã danh mục topping trong bảng categories
        private const int ToppingCategoryId = 4;

        // ==================== DANH SÁCH TOPPING ====================
        public ActionResult Index(string tuKhoa = "", string trangThai = "")
        {
            tuKhoa = (tuKhoa ?? "").Trim();
            trangThai = (trangThai ?? "").Trim().ToLowerInvariant();

            var danhSach = db.toppings
                .AsNoTracking()
                .OrderBy(t => t.id)
                .ToList();

            ViewBag.TongTopping = danhSach.Count;
            ViewBag.DangBan = danhSach.Count(t => t.status);
            ViewBag.NgungBan = danhSach.Count(t => !t.status);

            // Tìm kiếm theo mã, tên hoặc giá
            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string keyword = tuKhoa.ToLowerInvariant();
                danhSach = danhSach.Where(t =>
                    t.id.ToString() == keyword ||
                    (t.name ?? "").ToLowerInvariant().Contains(keyword) ||
                    t.price.ToString("0.##").Contains(keyword)
                ).ToList();
            }

            // Lọc trạng thái bán
            if (trangThai == "dang-ban")
            {
                danhSach = danhSach.Where(t => t.status).ToList();
            }
            else if (trangThai == "ngung-ban")
            {
                danhSach = danhSach.Where(t => !t.status).ToList();
            }

            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;
            ViewBag.SoKetQua = danhSach.Count;

            return View(danhSach);
        }

        // ==================== GIAO DIỆN THÊM TOPPING ====================
        [HttpGet]
        public ActionResult Create()
        {
            var model = new toppings
            {
                status = true,
                price = 5000m
            };

            return View(model);
        }

        // ==================== XỬ LÝ THÊM TOPPING ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(
            toppings model,
            HttpPostedFileBase ImageFile,
            string priceRaw = null)
        {
            if (model == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            ApplyFlexiblePrice(model, priceRaw);
            ValidateToppingModel(model, null);

            string savedImagePath = null;

            // Kiểm tra và lưu hình ảnh
            if (ModelState.IsValid &&
                ImageFile != null &&
                ImageFile.ContentLength > 0)
            {
                string imgError;

                if (!ProductImageHelper.TrySaveUploadedImage(
                    ImageFile,
                    Server,
                    model.name,
                    out savedImagePath,
                    out imgError))
                {
                    ModelState.AddModelError("ImageFile", imgError);
                }
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    // Thêm vào bảng toppings
                    var entity = new toppings
                    {
                        name = model.name.Trim(),
                        price = model.price,
                        image = savedImagePath,
                        status = model.status
                    };

                    db.toppings.Add(entity);

                    // Đồng bộ sang bảng products để hiển thị trang chủ
                    SyncToppingToProduct(entity);

                    // Lưu đồng thời cả hai bảng
                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] =
                        $"Đã thêm topping \"{entity.name}\" thành công!";

                    return RedirectToAction("Index");
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    System.Diagnostics.Trace.TraceError(ex.ToString());

                    ModelState.AddModelError(
                        "",
                        "Không thể thêm và đồng bộ topping. Vui lòng kiểm tra lại dữ liệu.");

                    return View(model);
                }
            }
        }

        // ==================== GIAO DIỆN CẬP NHẬT TOPPING ====================
        [HttpGet]
        public ActionResult Edit(int? id)
        {
            if (!id.HasValue)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            var entity = db.toppings.Find(id.Value);

            if (entity == null)
            {
                return HttpNotFound();
            }

            return View(entity);
        }

        // ==================== XỬ LÝ CẬP NHẬT TOPPING ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(
            toppings model,
            HttpPostedFileBase ImageFile,
            string priceRaw = null)
        {
            if (model == null)
            {
                return new HttpStatusCodeResult(HttpStatusCode.BadRequest);
            }

            var entity = db.toppings.Find(model.id);

            if (entity == null)
            {
                return HttpNotFound();
            }

            // Lưu tên cũ để tìm sản phẩm tương ứng khi đổi tên topping
            string oldName = entity.name;
            string oldImagePath = entity.image;
            string savedImagePath = oldImagePath;

            ApplyFlexiblePrice(model, priceRaw);
            ValidateToppingModel(model, entity.id);

            // Giữ nguyên ảnh cũ nếu không chọn ảnh mới
            if (ModelState.IsValid &&
                ImageFile != null &&
                ImageFile.ContentLength > 0)
            {
                string imgError;
                string newImagePath;

                if (ProductImageHelper.TrySaveUploadedImage(
                    ImageFile,
                    Server,
                    model.name,
                    out newImagePath,
                    out imgError))
                {
                    savedImagePath = newImagePath;
                }
                else
                {
                    ModelState.AddModelError("ImageFile", imgError);
                }
            }

            if (!ModelState.IsValid)
            {
                model.image = oldImagePath;
                return View(model);
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    // Cập nhật bảng toppings
                    entity.name = model.name.Trim();
                    entity.price = model.price;
                    entity.status = model.status;
                    entity.image = savedImagePath;

                    // Đồng bộ tên, giá, ảnh và trạng thái sang products
                    SyncToppingToProduct(entity, oldName);

                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] =
                        $"Đã cập nhật topping \"{entity.name}\" thành công!";

                    return RedirectToAction("Index");
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    System.Diagnostics.Trace.TraceError(ex.ToString());

                    ModelState.AddModelError(
                        "",
                        "Không thể cập nhật và đồng bộ topping. Vui lòng thử lại.");

                    model.image = oldImagePath;
                    return View(model);
                }
            }
        }

        // ==================== ẨN HOẶC MỞ BÁN LẠI TOPPING ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var entity = db.toppings.Find(id);

            if (entity == null)
            {
                return HttpNotFound();
            }

            using (var transaction = db.Database.BeginTransaction())
            {
                try
                {
                    // Đổi trạng thái trong bảng toppings
                    entity.status = !entity.status;

                    // Đồng bộ trạng thái sang bảng products
                    SyncToppingToProduct(entity, entity.name);

                    db.SaveChanges();
                    transaction.Commit();

                    TempData["SuccessMessage"] = entity.status
                        ? $"Đã mở bán lại topping \"{entity.name}\"."
                        : $"Đã ngừng bán topping \"{entity.name}\".";
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    System.Diagnostics.Trace.TraceError(ex.ToString());

                    TempData["ErrorMessage"] =
                        "Không thể thay đổi trạng thái topping.";
                }
            }

            return RedirectToAction("Index");
        }

        // ==================== ĐỒNG BỘ TOPPING SANG PRODUCTS ====================
        private void SyncToppingToProduct(
            toppings topping,
            string oldName = null)
        {
            // Kiểm tra danh mục topping tồn tại
            var category = db.categories.Find(ToppingCategoryId);

            if (category == null ||
                string.IsNullOrWhiteSpace(category.name) ||
                !category.name.ToLowerInvariant().Contains("topping"))
            {
                throw new InvalidOperationException(
                    "Không tìm thấy danh mục topping tương ứng.");
            }

            string newName = topping.name.Trim().ToLowerInvariant();
            string lookupName = string.IsNullOrWhiteSpace(oldName)
                ? newName
                : oldName.Trim().ToLowerInvariant();

            // Tìm sản phẩm tương ứng dựa vào tên cũ
            var matchingProducts = db.products
                .Where(p =>
                    p.category_id == ToppingCategoryId &&
                    p.name.Trim().ToLower() == lookupName)
                .Take(2)
                .ToList();

            if (matchingProducts.Count > 1)
            {
                throw new InvalidOperationException(
                    "Có nhiều sản phẩm topping trùng tên.");
            }

            var product = matchingProducts.FirstOrDefault();

            // Không cho phép đổi tên thành tên sản phẩm khác đã tồn tại
            var conflictingProducts = db.products
                .Where(p =>
                    p.category_id == ToppingCategoryId &&
                    p.name.Trim().ToLower() == newName)
                .ToList();

            if (conflictingProducts.Any(p =>
                product == null || p.id != product.id))
            {
                throw new InvalidOperationException(
                    "Tên sản phẩm topping đã tồn tại.");
            }

            if (product == null)
            {
                // Chưa tồn tại trong products thì tạo mới
                product = new products
                {
                    category_id = ToppingCategoryId,
                    name = topping.name.Trim(),
                    price = topping.price,
                    image = topping.image,
                    description = "Topping thơm ngon dùng kèm thức uống.",
                    status = topping.status,
                    is_featured = false
                };

                db.products.Add(product);
            }
            else
            {
                // Đã tồn tại thì cập nhật, không tạo trùng sản phẩm
                product.name = topping.name.Trim();
                product.price = topping.price;
                product.image = topping.image;
                product.status = topping.status;
            }
        }

        // ==================== KIỂM TRA DỮ LIỆU TOPPING ====================
        private void ValidateToppingModel(
            toppings model,
            int? existingId)
        {
            if (string.IsNullOrWhiteSpace(model.name))
            {
                ModelState.AddModelError(
                    "name",
                    "Tên topping không được để trống.");
            }
            else
            {
                model.name = model.name.Trim();

                if (model.name.Length > 100)
                {
                    ModelState.AddModelError(
                        "name",
                        "Tên topping tối đa 100 ký tự.");
                }
                else
                {
                    string normalizedName =
                        model.name.ToLowerInvariant();

                    var query = db.toppings.Where(t =>
                        t.name.Trim().ToLower() == normalizedName);

                    if (existingId.HasValue)
                    {
                        query = query.Where(
                            t => t.id != existingId.Value);
                    }

                    if (query.Any())
                    {
                        ModelState.AddModelError(
                            "name",
                            "Tên topping đã tồn tại trong hệ thống.");
                    }
                }
            }

            if (model.price < 0)
            {
                ModelState.AddModelError(
                    "price",
                    "Giá topping không được âm.");
            }
            else if (model.price > 9999999999.99m)
            {
                ModelState.AddModelError(
                    "price",
                    "Giá topping vượt quá giới hạn cho phép.");
            }
            else if (decimal.Round(model.price, 2) != model.price)
            {
                ModelState.AddModelError(
                    "price",
                    "Giá topping chỉ được có tối đa 2 chữ số thập phân.");
            }
        }

        // ==================== XỬ LÝ ĐỊNH DẠNG GIÁ TIỀN ====================
        private void ApplyFlexiblePrice(
            toppings model,
            string priceRaw)
        {
            var priceState = ModelState["price"];
            string rawValue = priceRaw;

            if (string.IsNullOrWhiteSpace(rawValue) &&
                priceState != null &&
                priceState.Value != null)
            {
                rawValue = priceState.Value.AttemptedValue;
            }

            if (string.IsNullOrWhiteSpace(rawValue))
            {
                ModelState.AddModelError(
                    "price",
                    "Giá topping không được để trống.");

                return;
            }

            decimal parsedPrice;

            if (FlexibleDecimalModelBinder.TryParseFlexibleDecimal(
                rawValue,
                out parsedPrice))
            {
                model.price = parsedPrice;

                if (priceState != null)
                {
                    priceState.Errors.Clear();
                }
            }
            else
            {
                ModelState.AddModelError(
                    "price",
                    "Giá topping không hợp lệ.");
            }
        }
    }
}