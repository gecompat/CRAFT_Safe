-- The restore adapter cannot import devices, permissions or operation receipts.
IF DB_NAME() <> N'SafeSyntheticRestore' THROW 51000, 'Invalid target', 1;
IF OBJECT_ID('dbo.SafeRestoreVersion', 'U') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
        THROW 51001, 'Unexpected schema', 1;

    CREATE TABLE dbo.SafeRestoreVersion (
        SchemaVersion int PRIMARY KEY CHECK (SchemaVersion = 1)
    );
    INSERT dbo.SafeRestoreVersion VALUES (1);

    CREATE TABLE dbo.SafeRestored (
        RecordId uniqueidentifier PRIMARY KEY,
        Revision int NOT NULL CHECK (Revision > 0),
        Ciphertext varbinary(max) NOT NULL CHECK (DATALENGTH(Ciphertext) BETWEEN 28 AND 16384)
    );
END;
IF NOT EXISTS (SELECT 1 FROM dbo.SafeRestoreVersion WHERE SchemaVersion = 1)
    OR OBJECT_ID('dbo.SafeRestored', 'U') IS NULL
    THROW 51002, 'Incomplete schema', 1;
