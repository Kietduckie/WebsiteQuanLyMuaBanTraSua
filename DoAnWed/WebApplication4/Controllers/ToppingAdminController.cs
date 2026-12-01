using System;
using System.Data.Entity;
using System.Globalization;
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
        // GET: /ToppingAdmin
        public ActionResult Index(string tuKhoa, string trangThai)
        {
            var query = db.toppings.AsQueryable();

            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.Trim();
                query = query.Where(t => t.name.Contains(kw));
            }

            if (trangThai == "dang-ban")
            {
                query = query.Where(t => t.status);
            }
            else if (trangThai == "ngung-ban")
            {
                query = query.Where(t => !t.status);
            }

            ViewBag.TuKhoa = tuKhoa;
            ViewBag.TrangThai = trangThai;

            var dsTopping = query.OrderByDescending(t => t.id).ToList();
            return View(dsTopping);
        }

        // GET: /ToppingAdmin/Create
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

        // POST: /ToppingAdmin/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(toppings model, HttpPostedFileBase ImageFile, string priceRaw = null)
        {
            ApplyFlexiblePrice(model, priceRaw);
            ValidateToppingModel(model, existingId: null);

            string savedImagePath = null;
            if (ModelState.IsValid && ImageFile != null && ImageFile.ContentLength > 0)
            {
                if (!ProductImageHelper.TrySaveUploadedImage(ImageFile, Server, model.name, out savedImagePath, out string imgError))
                {
                    ModelState.AddModelError("ImageFile", imgError);
                }
            }

            if (ModelState.IsValid)
            {
                var entity = new toppings
                {
                    name = model.name.Trim(),
                    price = model.price,
                    image = savedImagePath,
                    status = model.status
                };

                db.toppings.Add(entity);
                db.SaveChanges();

                TempData["SuccessMessage"] = $"Đã thêm topping \"{entity.name}\" thành công!";
                return RedirectToAction("Index");
            }

            return View(model);
        }

        // GET: /ToppingAdmin/Edit/5
        [HttpGet]
        public ActionResult Edit(int? id)
        {
            if (id == null)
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

        // POST: /ToppingAdmin/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(toppings model, HttpPostedFileBase ImageFile, string priceRaw = null)
        {
            var entity = db.toppings.Find(model.id);
            if (entity == null)
            {
                return HttpNotFound();
            }

            ApplyFlexiblePrice(model, priceRaw);
            ValidateToppingModel(model, existingId: entity.id);

            string savedImagePath = entity.image;
            if (ModelState.IsValid && ImageFile != null && ImageFile.ContentLength > 0)
            {
                if (!ProductImageHelper.TrySaveUploadedImage(ImageFile, Server, model.name, out savedImagePath, out string imgError))
                {
                    ModelState.AddModelError("ImageFile", imgError);
                }
            }

            if (ModelState.IsValid)
            {
                entity.name = model.name.Trim();
                entity.price = model.price;
                entity.status = model.status;
                entity.image = savedImagePath;

                db.SaveChanges();

                TempData["SuccessMessage"] = $"Đã cập nhật topping \"{entity.name}\" thành công!";
                return RedirectToAction("Index");
            }

            model.image = entity.image;
            return View(model);
        }

        // POST: /ToppingAdmin/ToggleStatus/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var entity = db.toppings.Find(id);
            if (entity == null)
            {
                return HttpNotFound();
            }

            entity.status = !entity.status;
            db.SaveChanges();

            TempData["SuccessMessage"] = entity.status
                ? $"Đã mở bán lại topping \"{entity.name}\"."
                : $"Đã ẩn (ngừng bán) topping \"{entity.name}\".";

            return RedirectToAction("Index");
        }

        private void ValidateToppingModel(toppings model, int? existingId)
        {
            if (string.IsNullOrWhiteSpace(model.name))
            {
                ModelState.AddModelError("name", "Tên topping không được để trống.");
            }
            else
            {
                string trimmed = model.name.Trim();
                if (trimmed.Length > 100)
                {
                    ModelState.AddModelError("name", "Tên topping tối đa 100 ký tự.");
                }
                else
                {
                    bool exists = existingId.HasValue
                        ? db.toppings.Any(t => t.id != existingId.Value && t.name.ToLower() == trimmed.ToLower())
                        : db.toppings.Any(t => t.name.ToLower() == trimmed.ToLower());

                    if (exists)
                    {
                        ModelState.AddModelError("name", "Tên topping này đã tồn tại trong hệ thống.");
                    }
                }
            }

            if (model.price < 0)
            {
                ModelState.AddModelError("price", "Giá topping không được âm.");
            }
            else if (model.price > 9999999999.99m)
            {
                ModelState.AddModelError("price", "Giá topping vượt quá giới hạn cho phép.");
            }
        }

        private void ApplyFlexiblePrice(toppings model, string priceRaw)
        {
            if (!string.IsNullOrWhiteSpace(priceRaw))
            {
                string clean = priceRaw.Trim().Replace(" ", "");
                decimal parsed;
                if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ||
                    decimal.TryParse(clean, NumberStyles.Any, CultureInfo.GetCultureInfo("vi-VN"), out parsed))
                {
                    model.price = parsed;
                }
                else
                {
                    clean = clean.Replace(",", ".");
                    if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
                    {
                        model.price = parsed;
                    }
                }
            }
        }
    }
}
