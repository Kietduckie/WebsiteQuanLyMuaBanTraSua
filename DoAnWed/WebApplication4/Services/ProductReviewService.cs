using System;
using System.Collections.Generic;
using System.Linq;
using WebApplication4.Models;

namespace WebApplication4.Services
{
    /// <summary>
    /// Dịch vụ quản lý Đánh giá sao, Bình luận sản phẩm và Thống kê lượt bán thực tế (TV2).
    /// Hoạt động an toàn với CSDL EF Database-First bằng cách tự động khởi tạo bảng product_reviews nếu chưa có
    /// và fallback an toàn khi CSDL chưa kết nối.
    /// </summary>
    public static class ProductReviewService
    {
        private static readonly object SchemaLock = new object();
        private static volatile bool _schemaEnsured;

        public static bool EnsureSchema(QuanLyMuaBanTraSuaEntities db)
        {
            if (db == null) return false;
            if (_schemaEnsured) return true;

            lock (SchemaLock)
            {
                if (_schemaEnsured) return true;
                try
                {
                    int exists = db.Database.SqlQuery<int>(
                        "SELECT CASE WHEN OBJECT_ID('dbo.product_reviews', 'U') IS NOT NULL THEN 1 ELSE 0 END"
                    ).FirstOrDefault();

                    if (exists == 0)
                    {
                        db.Database.ExecuteSqlCommand(@"
IF OBJECT_ID('dbo.product_reviews', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.product_reviews (
        id                   INT IDENTITY(1,1) PRIMARY KEY,
        product_id           INT            NOT NULL,
        user_id              INT            NOT NULL,
        rating               INT            NOT NULL CONSTRAINT CK_product_reviews_rating CHECK (rating >= 1 AND rating <= 5),
        comment              NVARCHAR(1000) NULL,
        is_verified_purchase BIT            NOT NULL CONSTRAINT DF_product_reviews_verified DEFAULT (0),
        created_at           DATETIME       NOT NULL CONSTRAINT DF_product_reviews_created DEFAULT (GETDATE()),
        updated_at           DATETIME       NULL
    );

    CREATE UNIQUE INDEX UX_product_reviews_product_user
        ON dbo.product_reviews (product_id, user_id);

    CREATE INDEX IX_product_reviews_product_created
        ON dbo.product_reviews (product_id, created_at DESC);
END");
                    }

                    _schemaEnsured = true;
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static Dictionary<int, ProductSocialStats> GetProductStatsMap(
            QuanLyMuaBanTraSuaEntities db,
            IEnumerable<int> productIds)
        {
            var idSet = new HashSet<int>((productIds ?? Enumerable.Empty<int>()).Where(id => id > 0));
            var result = idSet.ToDictionary(
                id => id,
                id => new ProductSocialStats { ProductId = id }
            );

            if (db == null || idSet.Count == 0)
            {
                return result;
            }

            try
            {
                // 1. Thống kê số lượng ly đã bán thực tế từ order_items (bỏ qua đơn đã hủy)
                var idList = idSet.ToList();
                var soldRows = db.order_items
                    .Where(oi => idList.Contains(oi.product_id)
                              && oi.orders != null
                              && oi.orders.status.ToLower() != "cancelled"
                              && oi.orders.status.ToLower() != "canceled")
                    .GroupBy(oi => oi.product_id)
                    .Select(g => new
                    {
                        ProductId = g.Key,
                        SoldCount = g.Sum(x => (int?)x.quantity) ?? 0
                    })
                    .ToList();

                foreach (var row in soldRows)
                {
                    if (result.TryGetValue(row.ProductId, out var stat))
                    {
                        stat.SoldCount = row.SoldCount;
                    }
                }
            }
            catch
            {
                // Giữ mặc định SoldCount = 0 nếu chưa kết nối DB
            }

            try
            {
                // 2. Thống kê số lượt đánh giá và điểm sao trung bình từ product_reviews
                if (EnsureSchema(db))
                {
                    var reviewAggs = db.Database.SqlQuery<ReviewAggregateRow>(
                        @"SELECT product_id,
                                 COUNT(1) AS review_count,
                                 ISNULL(AVG(CAST(rating AS FLOAT)), 0.0) AS avg_rating
                          FROM dbo.product_reviews
                          GROUP BY product_id"
                    ).ToList();

                    foreach (var agg in reviewAggs)
                    {
                        if (result.TryGetValue(agg.product_id, out var stat))
                        {
                            stat.ReviewCount = agg.review_count;
                            stat.AverageRating = Math.Round(agg.avg_rating, 1);
                        }
                    }
                }
            }
            catch
            {
                // Giữ mặc định ReviewCount = 0 nếu chưa kết nối DB
            }

            return result;
        }

        public static bool HasUserPurchasedProduct(QuanLyMuaBanTraSuaEntities db, int userId, int productId)
        {
            if (db == null || userId <= 0 || productId <= 0) return false;
            try
            {
                return db.order_items.Any(oi =>
                    oi.product_id == productId
                    && oi.orders != null
                    && oi.orders.user_id == userId
                    && oi.orders.status.ToLower() != "cancelled"
                    && oi.orders.status.ToLower() != "canceled");
            }
            catch
            {
                return false;
            }
        }

        public static ProductReviewSummaryViewModel GetProductReviewSummary(
            QuanLyMuaBanTraSuaEntities db,
            int productId,
            int? currentUserId,
            bool isAdmin,
            int? starFilter = null)
        {
            int? normalizedStar = (starFilter.HasValue && starFilter.Value >= 1 && starFilter.Value <= 5)
                ? starFilter
                : null;

            var summary = new ProductReviewSummaryViewModel
            {
                ProductId = productId,
                IsLoggedIn = currentUserId.HasValue && currentUserId.Value > 0,
                CanDeleteAny = isAdmin,
                SelectedStarFilter = normalizedStar
            };

            if (db == null || productId <= 0)
            {
                return summary;
            }

            try
            {
                summary.SoldCount = db.order_items
                    .Where(oi => oi.product_id == productId
                              && oi.orders != null
                              && oi.orders.status.ToLower() != "cancelled"
                              && oi.orders.status.ToLower() != "canceled")
                    .Sum(oi => (int?)oi.quantity) ?? 0;

                if (summary.IsLoggedIn)
                {
                    summary.HasPurchased = HasUserPurchasedProduct(db, currentUserId.Value, productId);
                }

                if (!EnsureSchema(db))
                {
                    return summary;
                }

                var rows = db.Database.SqlQuery<ReviewDetailRow>(
                    @"SELECT r.id,
                             r.product_id,
                             r.user_id,
                             ISNULL(u.name, N'Khách hàng') AS user_name,
                             r.rating,
                             r.comment,
                             r.is_verified_purchase,
                             r.created_at,
                             r.updated_at
                      FROM dbo.product_reviews r
                      LEFT JOIN dbo.users u ON u.id = r.user_id
                      WHERE r.product_id = @p0
                      ORDER BY ISNULL(r.updated_at, r.created_at) DESC, r.id DESC",
                    productId
                ).ToList();

                var allItems = rows.Select(r => MapRow(r, currentUserId)).ToList();
                summary.TotalReviews = allItems.Count;

                if (allItems.Count > 0)
                {
                    summary.AverageRating = Math.Round(allItems.Average(x => x.Rating), 1);
                    foreach (var item in allItems)
                    {
                        if (item.Rating >= 1 && item.Rating <= 5)
                        {
                            summary.StarCounts[item.Rating]++;
                        }
                    }
                }

                if (summary.IsLoggedIn)
                {
                    summary.CurrentUserReview = allItems.FirstOrDefault(x => x.UserId == currentUserId.Value);
                }

                summary.Reviews = normalizedStar.HasValue
                    ? allItems.Where(x => x.Rating == normalizedStar.Value).ToList()
                    : allItems;
            }
            catch
            {
                // Fallback an toàn nếu DB không khả dụng
            }

            return summary;
        }

        public static (bool Success, string Message, bool IsUpdated) SubmitReview(
            QuanLyMuaBanTraSuaEntities db,
            int productId,
            int userId,
            int rating,
            string comment)
        {
            if (db == null)
            {
                return (false, "Không thể kết nối cơ sở dữ liệu.", false);
            }

            if (userId <= 0)
            {
                return (false, "Vui lòng đăng nhập để gửi đánh giá.", false);
            }

            if (rating < 1 || rating > 5)
            {
                return (false, "Vui lòng chọn số sao từ 1 đến 5.", false);
            }

            string cleanComment = (comment ?? string.Empty).Trim();
            if (cleanComment.Length > 1000)
            {
                cleanComment = cleanComment.Substring(0, 1000);
            }

            try
            {
                bool productExists = db.products.Any(p => p.id == productId && p.status && p.categories.status);
                if (!productExists)
                {
                    return (false, "Sản phẩm không tồn tại hoặc đã ngừng bán.", false);
                }

                if (!EnsureSchema(db))
                {
                    return (false, "Hệ thống đánh giá đang tạm bận. Vui lòng thử lại sau.", false);
                }

                bool hasPurchased = HasUserPurchasedProduct(db, userId, productId);

                int? existingId = db.Database.SqlQuery<int?>(
                    "SELECT TOP 1 id FROM dbo.product_reviews WHERE product_id = @p0 AND user_id = @p1",
                    productId, userId
                ).FirstOrDefault();

                if (existingId.HasValue && existingId.Value > 0)
                {
                    db.Database.ExecuteSqlCommand(
                        @"UPDATE dbo.product_reviews
                          SET rating = @p0,
                              comment = @p1,
                              is_verified_purchase = CASE WHEN is_verified_purchase = 1 OR @p2 = 1 THEN 1 ELSE 0 END,
                              updated_at = GETDATE()
                          WHERE id = @p3",
                        rating,
                        string.IsNullOrWhiteSpace(cleanComment) ? (object)DBNull.Value : cleanComment,
                        hasPurchased ? 1 : 0,
                        existingId.Value
                    );
                    return (true, "Đã cập nhật đánh giá của bạn!", true);
                }

                db.Database.ExecuteSqlCommand(
                    @"INSERT INTO dbo.product_reviews (product_id, user_id, rating, comment, is_verified_purchase, created_at)
                      VALUES (@p0, @p1, @p2, @p3, @p4, GETDATE())",
                    productId,
                    userId,
                    rating,
                    string.IsNullOrWhiteSpace(cleanComment) ? (object)DBNull.Value : cleanComment,
                    hasPurchased ? 1 : 0
                );

                return (true, "Cảm ơn bạn đã gửi đánh giá cho món uống này!", false);
            }
            catch
            {
                return (false, "Không thể lưu đánh giá lúc này. Vui lòng thử lại.", false);
            }
        }

        public static (bool Success, string Message) DeleteReview(
            QuanLyMuaBanTraSuaEntities db,
            int reviewId,
            int userId,
            bool isAdmin)
        {
            if (db == null || reviewId <= 0 || userId <= 0)
            {
                return (false, "Yêu cầu xóa đánh giá không hợp lệ.");
            }

            try
            {
                if (!EnsureSchema(db))
                {
                    return (false, "Không thể kết nối dữ liệu đánh giá.");
                }

                int affected = isAdmin
                    ? db.Database.ExecuteSqlCommand("DELETE FROM dbo.product_reviews WHERE id = @p0", reviewId)
                    : db.Database.ExecuteSqlCommand("DELETE FROM dbo.product_reviews WHERE id = @p0 AND user_id = @p1", reviewId, userId);

                if (affected <= 0)
                {
                    return (false, "Không tìm thấy đánh giá hoặc bạn không có quyền xóa.");
                }

                return (true, "Đã xóa đánh giá.");
            }
            catch
            {
                return (false, "Không thể xóa đánh giá lúc này.");
            }
        }

        private static ProductReviewItemViewModel MapRow(ReviewDetailRow r, int? currentUserId)
        {
            string displayName = string.IsNullOrWhiteSpace(r.user_name) ? "Khách hàng" : r.user_name.Trim();
            string[] parts = displayName.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string initial = parts.Length > 0 ? parts[parts.Length - 1].Substring(0, 1).ToUpperInvariant() : "K";

            return new ProductReviewItemViewModel
            {
                Id = r.id,
                ProductId = r.product_id,
                UserId = r.user_id,
                UserName = displayName,
                UserInitial = initial,
                Rating = r.rating,
                Comment = r.comment ?? string.Empty,
                IsVerifiedPurchase = r.is_verified_purchase,
                CreatedAt = r.created_at,
                UpdatedAt = r.updated_at,
                IsOwner = currentUserId.HasValue && r.user_id == currentUserId.Value
            };
        }

        private class ReviewAggregateRow
        {
            public int product_id { get; set; }
            public int review_count { get; set; }
            public double avg_rating { get; set; }
        }

        private class ReviewDetailRow
        {
            public int id { get; set; }
            public int product_id { get; set; }
            public int user_id { get; set; }
            public string user_name { get; set; }
            public int rating { get; set; }
            public string comment { get; set; }
            public bool is_verified_purchase { get; set; }
            public DateTime created_at { get; set; }
            public DateTime? updated_at { get; set; }
        }
    }
}
