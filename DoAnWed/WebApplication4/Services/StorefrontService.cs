using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    internal static class StorefrontService
    {
        private static readonly object SchemaLock = new object();
        private static volatile bool schemaReady;
        internal static readonly TimeSpan StoreOffset = TimeSpan.FromHours(7);

        // Khởi tạo các bảng mới một lần và giữ nguyên banner đã được admin cấu hình.
        internal static void DamBaoCoBang(QuanLyMuaBanTraSuaEntities db)
        {
            if (schemaReady) return;
            lock (SchemaLock)
            {
                if (schemaReady) return;
                int tablesExist = db.Database.SqlQuery<int>(@"SELECT CASE
                    WHEN OBJECT_ID(N'dbo.store_banners', N'U') IS NOT NULL
                     AND OBJECT_ID(N'dbo.flash_sales', N'U') IS NOT NULL
                     AND OBJECT_ID(N'dbo.flash_sale_products', N'U') IS NOT NULL THEN 1 ELSE 0 END").Single();

                if (tablesExist == 0)
                {
                    using (var migration = typeof(StorefrontService).Assembly.GetManifestResourceStream("WebApplication4.App_Data.Migration_Storefront.sql"))
                    using (var reader = new StreamReader(migration))
                    using (var transaction = db.Database.BeginTransaction())
                    {
                        VoucherService.AcquireTransactionAppLock(db, "StorefrontSchema");
                        db.Database.ExecuteSqlCommand(reader.ReadToEnd());
                        transaction.Commit();
                    }
                }
                schemaReady = true;
            }
        }

        // Lấy danh sách banner theo thứ tự thêm, chỉ đọc ảnh tải lên khi trình duyệt yêu cầu.
        internal static List<StoreBanner> LayDanhSachBanner(QuanLyMuaBanTraSuaEntities db)
        {
            DamBaoCoBang(db);
            return db.Database.SqlQuery<StoreBanner>(@"SELECT id AS Id, alt_text AS AltText, image_url AS ImageUrl
                FROM dbo.store_banners ORDER BY id").ToList();
        }

        // Lấy ưu đãi có hiệu lực tại thời điểm tính giá.
        internal static Dictionary<int, FlashSaleOffer> LayUuDaiDangChay(QuanLyMuaBanTraSuaEntities db, DateTime now)
        {
            DamBaoCoBang(db);
            return db.Database.SqlQuery<FlashSaleOffer>(OfferQuery + @"
                WHERE s.starts_utc <= @now AND s.ends_utc > @now ORDER BY s.id DESC",
                new SqlParameter("@now", SqlDbType.DateTime2) { Value = now })
                .ToList().GroupBy(o => o.ProductId).ToDictionary(g => g.Key, g => g.First());
        }

        // Tìm lần bắt đầu ưu đãi tiếp theo có món đang bán để trang chủ biết lúc làm mới.
        internal static DateTime? LayLanBatDauTiepTheo(QuanLyMuaBanTraSuaEntities db, DateTime now)
        {
            return db.Database.SqlQuery<DateTime?>(@"SELECT MIN(s.starts_utc)
                FROM dbo.flash_sales s INNER JOIN dbo.flash_sale_products sp ON s.id = sp.sale_id
                INNER JOIN dbo.products p ON p.id = sp.product_id
                INNER JOIN dbo.categories c ON c.id = p.category_id
                WHERE s.starts_utc > @now AND p.status = 1 AND c.status = 1",
                new SqlParameter("@now", SqlDbType.DateTime2) { Value = now }).Single();
        }

        // Đọc toàn bộ chương trình và thông tin món tại lúc lập lịch.
        internal static List<FlashSaleOffer> LayLichSu(QuanLyMuaBanTraSuaEntities db)
        {
            DamBaoCoBang(db);
            return db.Database.SqlQuery<FlashSaleOffer>(OfferQuery + " ORDER BY s.starts_utc DESC, s.id DESC, sp.product_name").ToList();
        }

        // Áp dụng giá Flash Sale nếu có, các lựa chọn size và topping được tính riêng.
        internal static decimal LayGiaMon(IReadOnlyDictionary<int, FlashSaleOffer> offers, int productId, decimal basePrice)
        {
            return offers.TryGetValue(productId, out var offer) ? offer.TinhGiaSauGiam(basePrice) : basePrice;
        }

        private const string OfferQuery = @"SELECT s.id AS SaleId, sp.product_id AS ProductId,
            s.name AS Name, sp.product_name AS ProductName, sp.original_price AS OriginalPrice,
            s.discount_type AS DiscountType, s.discount_value AS DiscountValue,
            s.starts_utc AS StartsUtc, s.ends_utc AS EndsUtc
            FROM dbo.flash_sales s INNER JOIN dbo.flash_sale_products sp ON sp.sale_id = s.id";
    }
}
