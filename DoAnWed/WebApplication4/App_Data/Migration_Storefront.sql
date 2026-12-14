IF OBJECT_ID(N'dbo.store_banners', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.store_banners (
        id int IDENTITY(1,1) PRIMARY KEY,
        alt_text nvarchar(160) NOT NULL,
        image_url nvarchar(2048) NULL,
        image_data varbinary(max) NULL,
        content_type varchar(32) NULL,
        CONSTRAINT CK_store_banners_image CHECK (
            (image_url IS NOT NULL AND image_data IS NULL AND content_type IS NULL) OR
            (image_url IS NULL AND image_data IS NOT NULL AND content_type IS NOT NULL))
    );

    INSERT dbo.store_banners (alt_text, image_url) VALUES
        (N'Trà sữa Matcha', N'~/Images/banner-matcha.jpg'),
        (N'Cà phê đặc biệt', N'~/Images/banner-coffee.jpg'),
        (N'MilkTea Store', N'~/Images/Banner1.png'),
        (N'Ưu đãi MilkTea Store', N'~/Images/Banner2.png');
END;

IF OBJECT_ID(N'dbo.flash_sales', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.flash_sales (
        id int IDENTITY(1,1) PRIMARY KEY,
        name nvarchar(120) NOT NULL,
        discount_type varchar(12) NOT NULL,
        discount_value decimal(19,2) NOT NULL,
        starts_utc datetime2 NOT NULL,
        ends_utc datetime2 NOT NULL,
        CONSTRAINT CK_flash_sales_window CHECK (starts_utc < ends_utc),
        CONSTRAINT CK_flash_sales_discount CHECK (
            discount_value > 0 AND
            ((discount_type = 'percent' AND discount_value <= 100) OR
             (discount_type = 'amount' AND discount_value = FLOOR(discount_value))))
    );
    CREATE INDEX IX_flash_sales_window ON dbo.flash_sales (ends_utc, starts_utc);
END;

IF OBJECT_ID(N'dbo.flash_sale_products', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.flash_sale_products (
        sale_id int NOT NULL REFERENCES dbo.flash_sales (id),
        product_id int NOT NULL,
        product_name nvarchar(255) NOT NULL,
        original_price decimal(19,2) NOT NULL,
        PRIMARY KEY (sale_id, product_id)
    );
    CREATE INDEX IX_flash_sale_products_product ON dbo.flash_sale_products (product_id, sale_id);
END;
