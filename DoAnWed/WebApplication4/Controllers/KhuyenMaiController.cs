using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity.Infrastructure;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Web.Mvc;
using WebApplication4.Helpers;
using WebApplication4.Models;
using WebApplication4.Services;

namespace WebApplication4.Controllers
{
    public class KhuyenMaiController : AdminBaseController
    {
        private const string DynamicVoucherSelect = @"SELECT o.id AS Id, o.code AS Code,
            o.discount_type AS DiscountType, o.discount_value AS DiscountValue,
            o.min_order_amount AS MinOrderAmount, o.created_at AS CreatedAt, o.expires_at AS ExpiresAt,
            (SELECT COUNT(*) FROM user_vouchers w WHERE w.dynamic_offer_id = o.id AND w.used_at IS NOT NULL) AS UsedCount
            FROM dynamic_voucher_offers o";

        // GET: KhuyenMai
        public ActionResult Index(string tuKhoa, string trangThai, string nguon)
        {
            var query = db.promotions.AsQueryable();

            if (!string.IsNullOrWhiteSpace(tuKhoa))
            {
                string kw = tuKhoa.Trim().ToLower();
                query = query.Where(p => p.code.ToLower().Contains(kw) ||
                                         (p.description != null && p.description.ToLower().Contains(kw)));
            }

            // Phân loại theo ngày và lượt dùng giống điều kiện áp dụng của PromotionService.
            // Giữ các giá trị dang-bat và dang-tat cho những liên kết lọc hiện có.
            DateTime today = DateTime.Today;
            DateTime tomorrow = today.AddDays(1);
            switch (trangThai)
            {
                case "dang-bat":
                    query = query.Where(p => p.status);
                    break;
                case "dang-tat":
                    query = query.Where(p => !p.status);
                    break;
                case "dang-ap-dung":
                    query = query.Where(p => p.status && p.start_date < tomorrow && p.end_date >= today &&
                                             (!p.usage_limit.HasValue || p.used_count < p.usage_limit.Value));
                    break;
                case "chua-bat-dau":
                    query = query.Where(p => p.status && p.end_date >= today && p.start_date >= tomorrow);
                    break;
                case "het-han":
                    query = query.Where(p => p.status && p.end_date < today);
                    break;
                case "het-luot":
                    query = query.Where(p => p.status && p.start_date < tomorrow && p.end_date >= today &&
                                             p.usage_limit.HasValue && p.used_count >= p.usage_limit.Value);
                    break;
            }

            nguon = nguon == "admin" || nguon == "tu-sinh" ? nguon : null;
            var automatic = new List<DynamicVoucherAdminViewModel>();
            if (nguon != "admin" && VoucherService.HasVoucherSchema(db))
            {
                bool showActive = string.IsNullOrEmpty(trangThai) || trangThai == "dang-ap-dung" || trangThai == "dang-bat";
                bool showExpired = string.IsNullOrEmpty(trangThai) || trangThai == "het-han";
                if (showActive || showExpired)
                {
                    string keyword = string.IsNullOrWhiteSpace(tuKhoa) ? null : tuKhoa.Trim().ToUpperInvariant();
                    automatic = db.Database.SqlQuery<DynamicVoucherAdminViewModel>(DynamicVoucherSelect + @"
                        WHERE (@keyword IS NULL OR CHARINDEX(@keyword, UPPER(o.code)) > 0)
                          AND ((@showActive = 1 AND o.expires_at > @nowUtc)
                            OR (@showExpired = 1 AND o.expires_at <= @nowUtc))
                        ORDER BY o.id DESC",
                        new SqlParameter("@keyword", SqlDbType.NVarChar, -1) { Value = (object)keyword ?? DBNull.Value },
                        new SqlParameter("@showActive", showActive), new SqlParameter("@showExpired", showExpired),
                        new SqlParameter("@nowUtc", DateTime.UtcNow)).ToList();
                }
            }

            var vm = new KhuyenMaiIndexViewModel
            {
                DanhSachKhuyenMai = nguon == "tu-sinh" ? new List<promotions>() : query.OrderByDescending(p => p.id).ToList(),
                VoucherTuSinh = automatic,
                TuKhoa = tuKhoa,
                TrangThai = trangThai,
                Nguon = nguon
            };

            return View(vm);
        }

        // ==================== HIỂN THỊ CHỈNH SỬA VOUCHER TỰ SINH ====================
        [HttpGet]
        public ActionResult EditDynamic(int id)
        {
            var voucher = FindDynamicVoucher(id);

            if (voucher == null)
            {
                return HttpNotFound();
            }

            return View(voucher);
        }

        // ==================== LƯU CHỈNH SỬA VOUCHER TỰ SINH ====================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult EditDynamic(DynamicVoucherAdminViewModel model)
        {
            var voucher = FindDynamicVoucher(model.Id);

            if (voucher == null)
            {
                return HttpNotFound();
            }

            // Chuẩn hóa loại giảm giá
            model.DiscountType = (model.DiscountType ?? "")
                .Trim()
                .ToLowerInvariant();

            // Kiểm tra loại giảm giá
            if (model.DiscountType != "percent" &&
                model.DiscountType != "amount")
            {
                ModelState.AddModelError(
                    "DiscountType",
                    "Chọn giảm theo phần trăm hoặc số tiền.");
            }

            // Kiểm tra mức giảm
            if (model.DiscountValue <= 0m)
            {
                ModelState.AddModelError(
                    "DiscountValue",
                    "Mức giảm phải lớn hơn 0.");
            }
            else if (model.DiscountType == "percent" &&
                     model.DiscountValue > 100m)
            {
                ModelState.AddModelError(
                    "DiscountValue",
                    "Mức giảm phần trăm không được vượt quá 100%.");
            }
            else if (model.DiscountValue > 9999999999.99m)
            {
                ModelState.AddModelError(
                    "DiscountValue",
                    "Mức giảm vượt quá giới hạn cho phép.");
            }

            // Kiểm tra giá trị đơn tối thiểu
            if (model.MinOrderAmount < 0m)
            {
                ModelState.AddModelError(
                    "MinOrderAmount",
                    "Giá trị đơn tối thiểu không được âm.");
            }
            else if (model.MinOrderAmount > 9999999999.99m)
            {
                ModelState.AddModelError(
                    "MinOrderAmount",
                    "Giá trị đơn tối thiểu vượt quá giới hạn.");
            }

            // Khôi phục các thông tin do hệ thống quản lý
            model.Code = voucher.Code;
            model.CreatedAt = voucher.CreatedAt;
            model.ExpiresAt = voucher.ExpiresAt;
            model.UsedCount = voucher.UsedCount;

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Chỉ chỉnh sửa voucher còn thời gian phát hành
            if (voucher.ExpiresAt <= DateTime.UtcNow)
            {
                TempData["ErrorMessage"] =
                    "Voucher tự sinh đã hết thời gian phát hành.";

                return RedirectToAction(
                    "Index", new { nguon = "tu-sinh" });
            }

            try
            {
                int updated = db.Database.ExecuteSqlCommand(
                    @"UPDATE dbo.dynamic_voucher_offers
              SET discount_type = @p0,
                  discount_value = @p1,
                  min_order_amount = @p2,
                  tier_label = @p3
              WHERE id = @p4
                AND expires_at > @p5",
                    model.DiscountType,
                    model.DiscountValue,
                    model.MinOrderAmount,
                    model.DiscountType == "percent"
                        ? "silver"
                        : "bronze",
                    voucher.Id,
                    DateTime.UtcNow);

                if (updated == 0)
                {
                    ModelState.AddModelError(
                        "",
                        "Voucher không còn khả dụng để chỉnh sửa.");

                    return View(model);
                }

                TempData["SuccessMessage"] =
                    $"Đã cập nhật voucher tự sinh \"{voucher.Code}\".";

                return RedirectToAction(
                    "Index", new { nguon = "tu-sinh" });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());

                ModelState.AddModelError(
                    "",
                    "Không thể cập nhật voucher. Vui lòng thử lại.");

                return View(model);
            }
        }

        private DynamicVoucherAdminViewModel FindDynamicVoucher(int id)
        {
            if (!VoucherService.HasVoucherSchema(db)) return null;
            return db.Database.SqlQuery<DynamicVoucherAdminViewModel>(DynamicVoucherSelect + " WHERE o.id = @p0", id)
                .SingleOrDefault();
        }

        // GET: KhuyenMai/Create
        [HttpGet]
        public ActionResult Create()
        {
            var vm = new KhuyenMaiFormViewModel
            {
                discount_type = "percent",
                min_order_amount = 0,
                start_date_input = DateTime.Today.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture),
                end_date_input = DateTime.Today.AddDays(30).ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture),
                status = true
            };
            return View(vm);
        }

        // POST: KhuyenMai/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(KhuyenMaiFormViewModel model)
        {
            DateTime startDate, endDate;
            string normalizedCode = ValidatePromotionModel(model, isEdit: false, existingUsedCount: 0, out startDate, out endDate);

            if (ModelState.IsValid)
            {
                var entity = new promotions
                {
                    code = normalizedCode,
                    description = string.IsNullOrWhiteSpace(model.description) ? null : model.description.Trim(),
                    discount_type = model.discount_type.Trim().ToLowerInvariant(),
                    discount_value = model.discount_value,
                    min_order_amount = model.min_order_amount,
                    max_discount_amount = model.max_discount_amount,
                    start_date = startDate,
                    end_date = endDate,
                    usage_limit = model.usage_limit,
                    used_count = 0,
                    status = model.status
                };

                try
                {
                    db.promotions.Add(entity);
                    db.SaveChanges();

                    TempData["SuccessMessage"] = $"Đã tạo mã khuyến mãi \"{entity.code}\" thành công!";
                    return RedirectToAction("Index");
                }
                catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
                {
                    ModelState.AddModelError("code", $"Mã khuyến mãi \"{normalizedCode}\" đã tồn tại trong hệ thống.");
                }
            }

            model.code = normalizedCode;
            return View(model);
        }

        // GET: KhuyenMai/Edit/5
        [HttpGet]
        public ActionResult Edit(int? id)
        {
            if (id == null) return new HttpStatusCodeResult(HttpStatusCode.BadRequest);

            var entity = db.promotions.Find(id);
            if (entity == null) return HttpNotFound();

            var vm = new KhuyenMaiFormViewModel
            {
                id = entity.id,
                code = entity.code,
                description = entity.description,
                discount_type = (entity.discount_type ?? "percent").Trim().ToLowerInvariant(),
                discount_value = entity.discount_value,
                min_order_amount = entity.min_order_amount,
                max_discount_amount = entity.max_discount_amount,
                start_date_input = entity.start_date.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture),
                end_date_input = entity.end_date.ToString(DateInputHelper.DinhDangNgay, CultureInfo.InvariantCulture),
                usage_limit = entity.usage_limit,
                used_count = entity.used_count,
                status = entity.status
            };

            return View(vm);
        }

        // POST: KhuyenMai/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(KhuyenMaiFormViewModel model)
        {
            var entity = db.promotions.Find(model.id);
            if (entity == null) return HttpNotFound();

            model.used_count = entity.used_count;

            DateTime startDate, endDate;
            string normalizedCode = ValidatePromotionModel(model, isEdit: true, existingUsedCount: entity.used_count, out startDate, out endDate);

            if (ModelState.IsValid)
            {
                entity.code = normalizedCode;
                entity.description = string.IsNullOrWhiteSpace(model.description) ? null : model.description.Trim();
                entity.discount_type = model.discount_type.Trim().ToLowerInvariant();
                entity.discount_value = model.discount_value;
                entity.min_order_amount = model.min_order_amount;
                entity.max_discount_amount = model.max_discount_amount;
                entity.start_date = startDate;
                entity.end_date = endDate;
                entity.usage_limit = model.usage_limit;
                entity.status = model.status;
                // Giữ nguyên entity.used_count do hệ thống quản lý

                try
                {
                    db.SaveChanges();

                    TempData["SuccessMessage"] = $"Đã cập nhật mã khuyến mãi \"{entity.code}\" thành công!";
                    return RedirectToAction("Index");
                }
                catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
                {
                    ModelState.AddModelError("code", $"Mã khuyến mãi \"{normalizedCode}\" đã tồn tại trong hệ thống.");
                }
            }

            model.code = normalizedCode;
            return View(model);
        }

        // POST: KhuyenMai/ToggleStatus/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ToggleStatus(int id)
        {
            var entity = db.promotions.Find(id);
            if (entity == null) return HttpNotFound();

            entity.status = !entity.status;
            db.SaveChanges();

            TempData["SuccessMessage"] = entity.status
                ? $"Đã bật lại mã khuyến mãi \"{entity.code}\"."
                : $"Đã tắt mã khuyến mãi \"{entity.code}\".";

            return RedirectToAction("Index");
        }

        // POST: KhuyenMai/KiemTraThu (Xem trước tính giảm giá, KHÔNG tăng used_count)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public JsonResult KiemTraThu(string code, string subtotalInput)
        {
            decimal subtotal;
            if (!FlexibleDecimalModelBinder.TryParseFlexibleDecimal(subtotalInput, out subtotal) || subtotal < 0)
            {
                return Json(new
                {
                    isValid = false,
                    message = "Tổng tiền trước giảm không hợp lệ.",
                    discountAmount = 0m,
                    totalAfterDiscount = 0m
                });
            }

            var result = PromotionService.PreviewPromotion(db, code, subtotal);
            var viCulture = CultureInfo.GetCultureInfo("vi-VN");

            return Json(new
            {
                isValid = result.IsValid,
                message = result.Message,
                promotionId = result.PromotionId,
                code = result.Code,
                discountAmount = result.DiscountAmount,
                discountAmountFormatted = result.DiscountAmount.ToString("N0", viCulture) + " ₫",
                totalAfterDiscount = result.TotalAfterDiscount,
                totalAfterDiscountFormatted = result.TotalAfterDiscount.ToString("N0", viCulture) + " ₫"
            });
        }

        private string ValidatePromotionModel(
            KhuyenMaiFormViewModel model,
            bool isEdit,
            int existingUsedCount,
            out DateTime startDate,
            out DateTime endDate)
        {
            startDate = default(DateTime);
            endDate = default(DateTime);

            string normalizedCode = PromotionService.NormalizeCode(model.code);
            if (string.IsNullOrEmpty(normalizedCode))
            {
                ModelState.AddModelError("code", "Mã khuyến mãi không được để trống.");
            }
            else
            {
                if (normalizedCode.Length > 30)
                {
                    ModelState.AddModelError("code", "Mã khuyến mãi tối đa 30 ký tự.");
                }
                if (normalizedCode.Any(char.IsWhiteSpace))
                {
                    ModelState.AddModelError("code", "Mã khuyến mãi không được chứa khoảng trắng.");
                }

                bool duplicated = isEdit
                    ? db.promotions.Any(p => p.id != model.id && p.code.ToUpper() == normalizedCode)
                    : db.promotions.Any(p => p.code.ToUpper() == normalizedCode);

                if (duplicated)
                {
                    ModelState.AddModelError("code", $"Mã khuyến mãi \"{normalizedCode}\" đã tồn tại.");
                }
            }

            if (!string.IsNullOrWhiteSpace(model.description) && model.description.Trim().Length > 255)
            {
                ModelState.AddModelError("description", "Mô tả tối đa 255 ký tự.");
            }

            string type = (model.discount_type ?? string.Empty).Trim().ToLowerInvariant();
            if (type != "percent" && type != "amount")
            {
                ModelState.AddModelError("discount_type", "Loại khuyến mãi chỉ chấp nhận 'percent' hoặc 'amount'.");
            }
            else if (type == "percent")
            {
                if (model.discount_value <= 0m || model.discount_value > 100m)
                {
                    ModelState.AddModelError("discount_value", "Phần trăm giảm phải lớn hơn 0 và tối đa 100.");
                }
            }
            else
            {
                if (model.discount_value <= 0m)
                {
                    ModelState.AddModelError("discount_value", "Số tiền giảm phải lớn hơn 0.");
                }
                else if (model.discount_value > 9999999999.99m)
                {
                    ModelState.AddModelError("discount_value", "Số tiền giảm vượt quá giới hạn cho phép.");
                }
            }

            if (model.min_order_amount < 0m)
            {
                ModelState.AddModelError("min_order_amount", "Giá trị đơn tối thiểu không được âm.");
            }
            else if (model.min_order_amount > 9999999999.99m)
            {
                ModelState.AddModelError("min_order_amount", "Giá trị đơn tối thiểu vượt quá giới hạn cho phép.");
            }

            if (model.max_discount_amount.HasValue)
            {
                if (model.max_discount_amount.Value <= 0m)
                {
                    ModelState.AddModelError("max_discount_amount", "Mức giảm tối đa (nếu nhập) phải lớn hơn 0.");
                }
                else if (model.max_discount_amount.Value > 9999999999.99m)
                {
                    ModelState.AddModelError("max_discount_amount", "Mức giảm tối đa vượt quá giới hạn cho phép.");
                }
            }

            bool hasStart = DateInputHelper.TryParseDate(model.start_date_input, out startDate);
            if (!hasStart)
            {
                ModelState.AddModelError("start_date_input", "Ngày bắt đầu không hợp lệ.");
            }

            bool hasEnd = DateInputHelper.TryParseDate(model.end_date_input, out endDate);
            if (!hasEnd)
            {
                ModelState.AddModelError("end_date_input", "Ngày kết thúc không hợp lệ.");
            }

            if (hasStart && hasEnd && startDate > endDate)
            {
                ModelState.AddModelError("end_date_input", "Ngày bắt đầu không được sau ngày kết thúc.");
            }

            if (model.usage_limit.HasValue)
            {
                if (model.usage_limit.Value <= 0)
                {
                    ModelState.AddModelError("usage_limit", "Giới hạn lượt dùng phải là số nguyên dương.");
                }
                else if (isEdit && model.usage_limit.Value < existingUsedCount)
                {
                    ModelState.AddModelError("usage_limit", $"Giới hạn lượt dùng không được nhỏ hơn số lượt đã sử dụng ({existingUsedCount}).");
                }
            }

            return normalizedCode;
        }

        private static bool IsUniqueConstraintViolation(DbUpdateException ex)
        {
            Exception current = ex;
            while (current != null)
            {
                if (current is SqlException sqlEx && (sqlEx.Number == 2627 || sqlEx.Number == 2601))
                {
                    return true;
                }
                if (current.Message != null &&
                    (current.Message.IndexOf("UNIQUE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     current.Message.IndexOf("duplicate", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
                current = current.InnerException;
            }
            return false;
        }
    }
}
