-- Bootstrap only an empty synthetic database. Never reconstruct lost authority.
IF DB_NAME() <> N'SafeSyntheticCurrent' THROW 51000, 'Invalid target', 1;
IF OBJECT_ID('dbo.SafeWitness', 'U') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
        THROW 51001, 'Unexpected schema', 1;

    CREATE TABLE dbo.SafeWitness (
        SchemaVersion int PRIMARY KEY CHECK (SchemaVersion = 1),
        Available bit NOT NULL
    );
    INSERT dbo.SafeWitness VALUES (1, 1);

    CREATE TABLE dbo.SafeDevices (
        DeviceId uniqueidentifier PRIMARY KEY,
        Revoked bit NOT NULL
    );

    CREATE TABLE dbo.SafeRecords (
        RecordId uniqueidentifier PRIMARY KEY,
        Revision int NOT NULL CHECK (Revision > 0),
        Deleted bit NOT NULL,
        Digest binary(32) NOT NULL,
        Ciphertext varbinary(max) NULL CHECK (DATALENGTH(Ciphertext) BETWEEN 28 AND 16384),
        CHECK (Deleted=0 OR Ciphertext IS NULL)
    );

    -- Idempotency receipts contain a digest of the encrypted envelope only.
    CREATE TABLE dbo.SafeOperations (
        OperationId uniqueidentifier PRIMARY KEY,
        DeviceId uniqueidentifier NOT NULL REFERENCES dbo.SafeDevices,
        RecordId uniqueidentifier NOT NULL REFERENCES dbo.SafeRecords,
        Revision int NOT NULL,
        Digest binary(32) NOT NULL
    );

    CREATE TABLE dbo.SafeRequests (
        RequestId uniqueidentifier PRIMARY KEY,
        DeviceId uniqueidentifier NOT NULL REFERENCES dbo.SafeDevices,
        RecordId uniqueidentifier NOT NULL REFERENCES dbo.SafeRecords,
        Revision int NOT NULL,
        Restored bit NOT NULL,
        Approved bit NOT NULL,
        ExpiresUtc datetime2 NOT NULL
    );
END;
IF NOT EXISTS (SELECT 1 FROM dbo.SafeWitness WHERE SchemaVersion = 1)
    OR OBJECT_ID('dbo.SafeDevices', 'U') IS NULL OR OBJECT_ID('dbo.SafeRecords', 'U') IS NULL
    OR OBJECT_ID('dbo.SafeOperations', 'U') IS NULL OR OBJECT_ID('dbo.SafeRequests', 'U') IS NULL
    THROW 51002, 'Incomplete schema', 1;
