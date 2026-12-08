-- =============================================================
-- MIGRATION: Product Reviews & Ratings (TV2)
-- Idempotent: safe to run multiple times on QuanLyMuaBanTraSua
-- =============================================================

IF NOT EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.TABLES
    WHERE TABLE_NAME = 'product_reviews'
)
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

    PRINT 'Created table dbo.product_reviews';
END
ELSE
BEGIN
    PRINT 'Table dbo.product_reviews already exists';
END
GO
