-- =============================================================
-- MIGRATION: Voucher Wallet & Reward Wheel
-- Idempotent: safe to run multiple times on QuanLyMuaBanTraSua
-- Run against: (localdb)\MSSQLLocalDB / QuanLyMuaBanTraSua
-- All voucher/wheel timestamps are stored in UTC (GETUTCDATE).
-- =============================================================

-- ---------------------------------------------------------------
-- 1. user_vouchers  (wallet of saved/earned vouchers per user or guest)
-- ---------------------------------------------------------------
IF NOT EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.TABLES
    WHERE TABLE_NAME = 'user_vouchers'
)
BEGIN
    CREATE TABLE user_vouchers (
        id               INT IDENTITY(1,1) PRIMARY KEY,
        user_id          INT           NULL,              -- FK to users.id (NULL for anonymous guest)
        guest_key        NVARCHAR(64)  NULL,              -- persisted guest identifier until login merge
        promotion_id     INT           NULL,              -- FK to promotions.id (admin codes)
        dynamic_offer_id INT           NULL,              -- links to dynamic_voucher_offers.id
        dynamic_code     NVARCHAR(30)  NULL,              -- e.g. 'VOUCHER A3B' or 'WHEEL_XXXXXX'
        discount_type    NVARCHAR(20)  NOT NULL,          -- 'amount' | 'percent'
        discount_value   DECIMAL(10,2) NOT NULL,
        min_order_amount DECIMAL(10,2) NOT NULL DEFAULT 0,
        source           NVARCHAR(30)  NOT NULL DEFAULT 'dynamic', -- 'dynamic' | 'wheel'
        saved_at         DATETIME      NOT NULL DEFAULT GETUTCDATE(),
        expires_at       DATETIME      NOT NULL,          -- UTC: dynamic 10 min from save; wheel 7 days
        used_at          DATETIME      NULL,              -- UTC: set atomically inside order transaction
        used_order_id    INT           NULL
    );

    CREATE INDEX IX_user_vouchers_user_id      ON user_vouchers (user_id);
    CREATE INDEX IX_user_vouchers_dynamic_code ON user_vouchers (dynamic_code);
    PRINT 'Created table user_vouchers';
END
ELSE
BEGIN
    -- Upgrade from earlier draft schema if needed
    IF EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'user_vouchers' AND COLUMN_NAME = 'user_id' AND IS_NULLABLE = 'NO'
    )
    BEGIN
        ALTER TABLE user_vouchers ALTER COLUMN user_id INT NULL;
        PRINT 'Altered user_vouchers.user_id to NULL';
    END

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'user_vouchers' AND COLUMN_NAME = 'guest_key'
    )
    BEGIN
        ALTER TABLE user_vouchers ADD guest_key NVARCHAR(64) NULL;
        PRINT 'Added user_vouchers.guest_key';
    END

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'user_vouchers' AND COLUMN_NAME = 'dynamic_offer_id'
    )
    BEGIN
        ALTER TABLE user_vouchers ADD dynamic_offer_id INT NULL;
        PRINT 'Added user_vouchers.dynamic_offer_id';
    END

    IF EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'user_vouchers' AND COLUMN_NAME = 'dynamic_code' AND CHARACTER_MAXIMUM_LENGTH < 30
    )
    BEGIN
        ALTER TABLE user_vouchers ALTER COLUMN dynamic_code NVARCHAR(30) NULL;
    END

    -- Drop legacy unique constraint on (user_id, dynamic_code) so codes can be reused across years
    IF EXISTS (
        SELECT 1 FROM sys.key_constraints
        WHERE name = 'UQ_user_vouchers_user_dynamic'
          AND parent_object_id = OBJECT_ID('dbo.user_vouchers')
    )
    BEGIN
        ALTER TABLE dbo.user_vouchers DROP CONSTRAINT UQ_user_vouchers_user_dynamic;
        PRINT 'Dropped legacy UQ_user_vouchers_user_dynamic';
    END

    PRINT 'Table user_vouchers verified';
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_user_vouchers_guest_key' AND object_id = OBJECT_ID('dbo.user_vouchers')
)
BEGIN
    CREATE INDEX IX_user_vouchers_guest_key
        ON dbo.user_vouchers (guest_key)
        WHERE guest_key IS NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_user_vouchers_user_offer' AND object_id = OBJECT_ID('dbo.user_vouchers')
)
BEGIN
    CREATE UNIQUE INDEX UX_user_vouchers_user_offer
        ON dbo.user_vouchers (user_id, dynamic_offer_id)
        WHERE user_id IS NOT NULL AND dynamic_offer_id IS NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_user_vouchers_guest_offer' AND object_id = OBJECT_ID('dbo.user_vouchers')
)
BEGIN
    CREATE UNIQUE INDEX UX_user_vouchers_guest_offer
        ON dbo.user_vouchers (guest_key, dynamic_offer_id)
        WHERE guest_key IS NOT NULL AND dynamic_offer_id IS NOT NULL;
END
GO


-- ---------------------------------------------------------------
-- 2. dynamic_voucher_offers  (rotating "VOUCHER XXX" slots)
--    One row per 5-minute offer slot; code is NOT globally unique
--    so 36^3 codes can be safely reused across years.
-- ---------------------------------------------------------------
IF NOT EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.TABLES
    WHERE TABLE_NAME = 'dynamic_voucher_offers'
)
BEGIN
    CREATE TABLE dynamic_voucher_offers (
        id               INT IDENTITY(1,1) PRIMARY KEY,
        code             NVARCHAR(30)  NOT NULL,          -- e.g. 'VOUCHER A3B'
        discount_type    NVARCHAR(20)  NOT NULL,          -- 'amount' | 'percent'
        discount_value   DECIMAL(10,2) NOT NULL,
        min_order_amount DECIMAL(10,2) NOT NULL DEFAULT 0,
        tier_label       NVARCHAR(50)  NULL,              -- e.g. 'bronze_5k'
        created_at       DATETIME      NOT NULL DEFAULT GETUTCDATE(),
        expires_at       DATETIME      NOT NULL           -- UTC: created_at + 5 minutes
    );
    PRINT 'Created table dynamic_voucher_offers';
END
ELSE
BEGIN
    IF EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'dynamic_voucher_offers' AND COLUMN_NAME = 'code' AND CHARACTER_MAXIMUM_LENGTH < 30
    )
    BEGIN
        -- Drop any unique constraint on code before altering column length
        DECLARE @uqName NVARCHAR(128);
        SELECT TOP 1 @uqName = kc.name
        FROM sys.key_constraints kc
        INNER JOIN sys.index_columns ic ON kc.parent_object_id = ic.object_id AND kc.unique_index_id = ic.index_id
        INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
        WHERE kc.parent_object_id = OBJECT_ID('dbo.dynamic_voucher_offers')
          AND kc.type = 'UQ'
          AND c.name = 'code';

        IF @uqName IS NOT NULL
        BEGIN
            EXEC('ALTER TABLE dbo.dynamic_voucher_offers DROP CONSTRAINT [' + @uqName + ']');
            PRINT 'Dropped legacy unique constraint on dynamic_voucher_offers.code';
        END

        ALTER TABLE dbo.dynamic_voucher_offers ALTER COLUMN code NVARCHAR(30) NOT NULL;
    END
    ELSE
    BEGIN
        -- Ensure any global UNIQUE constraint on code is removed for multi-year code reuse
        DECLARE @uqCodeName NVARCHAR(128);
        SELECT TOP 1 @uqCodeName = kc.name
        FROM sys.key_constraints kc
        INNER JOIN sys.index_columns ic ON kc.parent_object_id = ic.object_id AND kc.unique_index_id = ic.index_id
        INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
        WHERE kc.parent_object_id = OBJECT_ID('dbo.dynamic_voucher_offers')
          AND kc.type = 'UQ'
          AND c.name = 'code';

        IF @uqCodeName IS NOT NULL
        BEGIN
            EXEC('ALTER TABLE dbo.dynamic_voucher_offers DROP CONSTRAINT [' + @uqCodeName + ']');
            PRINT 'Dropped legacy unique constraint on dynamic_voucher_offers.code';
        END
    END

    PRINT 'Table dynamic_voucher_offers verified';
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_dynamic_voucher_offers_expires_at' AND object_id = OBJECT_ID('dbo.dynamic_voucher_offers')
)
BEGIN
    CREATE INDEX IX_dynamic_voucher_offers_expires_at
        ON dbo.dynamic_voucher_offers (expires_at DESC);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_dynamic_voucher_offers_code' AND object_id = OBJECT_ID('dbo.dynamic_voucher_offers')
)
BEGIN
    CREATE INDEX IX_dynamic_voucher_offers_code
        ON dbo.dynamic_voucher_offers (code, expires_at DESC);
END
GO


-- ---------------------------------------------------------------
-- 3. reward_wheel_spins  (one record per qualifying order spin)
-- ---------------------------------------------------------------
IF NOT EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.TABLES
    WHERE TABLE_NAME = 'reward_wheel_spins'
)
BEGIN
    CREATE TABLE reward_wheel_spins (
        id              INT IDENTITY(1,1) PRIMARY KEY,
        order_id        INT           NOT NULL UNIQUE,   -- one spin per order
        user_id         INT           NOT NULL,
        spin_result_pct INT           NOT NULL,          -- 8 | 10 | 12 | 50
        user_voucher_id INT           NULL,              -- FK to user_vouchers.id after spin
        spun_at         DATETIME      NULL,              -- UTC: NULL = not yet spun
        created_at      DATETIME      NOT NULL DEFAULT GETUTCDATE()
    );

    CREATE INDEX IX_reward_wheel_order ON reward_wheel_spins (order_id);
    CREATE INDEX IX_reward_wheel_user  ON reward_wheel_spins (user_id);
    PRINT 'Created table reward_wheel_spins';
END
ELSE
    PRINT 'Table reward_wheel_spins already exists – skipped';
GO


-- ---------------------------------------------------------------
-- 4. appconfig  (key-value store for configurable values)
-- ---------------------------------------------------------------
IF NOT EXISTS (
    SELECT 1 FROM INFORMATION_SCHEMA.TABLES
    WHERE TABLE_NAME = 'appconfig'
)
BEGIN
    CREATE TABLE appconfig (
        config_key   NVARCHAR(100) PRIMARY KEY,
        config_value NVARCHAR(MAX) NULL,
        updated_at   DATETIME NOT NULL DEFAULT GETUTCDATE()
    );

    INSERT INTO appconfig (config_key, config_value) VALUES
        ('GoogleMapsApiKey',   ''),
        ('StoreAddress',       N'140 Lê Trọng Tấn, P. Tây Thạnh, Q. Tân Phú, TP.HCM'),
        ('StorePhone',         '0901 000 001'),
        ('StoreEmail',         'milkteastore@local'),
        ('StoreOpenHours',     N'08:00 - 22:00 (Hằng ngày)'),
        ('StoreLatLng',        '10.7903,106.6316');

    PRINT 'Created table appconfig with seed keys';
END
ELSE
    PRINT 'Table appconfig already exists – skipped';
GO

PRINT 'Migration complete.';
GO
