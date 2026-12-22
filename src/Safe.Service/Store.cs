using System.Security.Cryptography;

namespace Safe.Service;

internal sealed class Store(Settings settings)
{
    internal async Task Initialize()
    {
        await Database.Initialize(settings.Current, "Current.v1.sql");
        await Database.Initialize(settings.Restore, "Restore.v1.sql");
    }

    internal async Task<IResult> Ready()
    {
        bool current = await Database.Run(settings.Current, async db =>
            await db.Scalar("SELECT CAST(Available AS int) FROM dbo.SafeWitness WHERE SchemaVersion=1") == 1);
        bool restored = await Database.Run(settings.Restore, async db =>
            await db.Scalar("SELECT SchemaVersion FROM dbo.SafeRestoreVersion WHERE SchemaVersion=1") == 1);
        return current && restored ? Results.Ok() : Results.StatusCode(503);
    }

    // All reads and mutations take the same SQL transaction lock before checking current rights.
    // The response is returned only after commit. A failed operation rolls back on disposal.
    internal Task<IResult> Run(HttpContext http, Func<Session, Task<IResult>> work, bool toggle = false) =>
        Database.Run<IResult>(settings.Current, async db =>
        {
            int? available = await db.Scalar("""
                SELECT CAST(Available AS int) FROM dbo.SafeWitness WITH (UPDLOCK, HOLDLOCK)
                WHERE SchemaVersion=1
                """);
            if (available is null || (!toggle && available != 1))
                return Results.Conflict();

            Guid device = Guid.Empty;
            if (http.GetEndpoint()?.Metadata.GetMetadata<AccessPolicy>()?.Role == Access.Device)
            {
                if (!Guid.TryParseExact(http.Request.Headers["X-Safe-Device"].ToString(), "D", out device)
                    || device == Guid.Empty || await db.Scalar(
                        "SELECT 1 FROM dbo.SafeDevices WHERE DeviceId=@device AND Revoked=0",
                        ("@device", device)) != 1)
                    return Results.StatusCode(403);
            }

            return await work(new Session(db, settings.Restore, device));
        });
}

internal sealed record AccessPolicy(Access Role);

internal sealed class Session(Database db, string restore, Guid device)
{
    // Test adapter only. The probe must finish simulated recovery before admitting a new ID.
    internal async Task<IResult> Admit(Guid id)
    {
        if (id == Guid.Empty)
            return Results.BadRequest();

        var revoked = await db.Scalar("SELECT CAST(Revoked AS int) FROM dbo.SafeDevices WHERE DeviceId=@id",
            ("@id", id));
        if (revoked == 1)
            return Results.Conflict();
        if (revoked is null)
            await db.Execute("INSERT dbo.SafeDevices VALUES (@id,0)", ("@id", id));
        return Results.NoContent();
    }

    internal async Task<IResult> Revoke(Guid id)
    {
        if (await db.Execute("UPDATE dbo.SafeDevices SET Revoked=1 WHERE DeviceId=@id", ("@id", id)) != 1)
            return Results.Conflict();
        await db.Execute("DELETE FROM dbo.SafeRequests WHERE DeviceId=@id", ("@id", id));
        return Results.NoContent();
    }

    internal async Task<IResult> SetWitness(bool available)
    {
        await db.Execute("""
            UPDATE dbo.SafeWitness SET Available=@available WHERE SchemaVersion=1;
            IF @available=0 DELETE FROM dbo.SafeRequests;
            """, ("@available", available));
        return Results.NoContent();
    }

    internal async Task<IResult> Put(Guid id, WriteRecord write)
    {
        if (id == Guid.Empty || write.OperationId == Guid.Empty || !Contract.Valid(write.Ciphertext)
            || write.ExpectedRevision is < 0 or int.MaxValue)
            return Results.BadRequest();

        var revision = write.ExpectedRevision + 1;
        var digest = SHA256.HashData(write.Ciphertext);
        int? duplicate = await db.Scalar("""
            SELECT CASE WHEN DeviceId=@device AND RecordId=@id AND Revision=@revision AND Digest=@digest
                THEN 1 ELSE 0 END FROM dbo.SafeOperations WHERE OperationId=@operation
            """, ("@device", device), ("@id", id), ("@revision", revision), ("@digest", digest),
            ("@operation", write.OperationId));
        if (duplicate.HasValue)
            return duplicate == 1 ? Results.Ok(new { revision }) : Results.Conflict();

        int? previous = await db.Scalar("""
            SELECT CASE WHEN Deleted=1 THEN -1 ELSE Revision END
            FROM dbo.SafeRecords WHERE RecordId=@id
            """, ("@id", id));
        if ((previous ?? 0) != write.ExpectedRevision)
            return Results.Conflict();

        if (previous is null)
        {
            if (await db.Scalar("SELECT COUNT(*) FROM dbo.SafeRecords WHERE Deleted=0")
                >= Contract.MaxEntries)
                return Results.Conflict();
            await db.Execute("INSERT dbo.SafeRecords VALUES (@id,1,0,@digest,@payload)",
                ("@id", id), ("@digest", digest), ("@payload", write.Ciphertext));
        }
        else
        {
            await db.Execute("""
                UPDATE dbo.SafeRecords SET Revision=@revision, Digest=@digest, Ciphertext=@payload WHERE RecordId=@id
                """, ("@id", id), ("@revision", revision), ("@digest", digest), ("@payload", write.Ciphertext));
        }
        await db.Execute("""
            INSERT dbo.SafeOperations VALUES (@operation,@device,@id,@revision,@digest)
            """, ("@operation", write.OperationId), ("@device", device), ("@id", id),
            ("@revision", revision), ("@digest", digest));
        return Results.Ok(new { revision });
    }

    internal async Task<IResult> Delete(Guid id, int expected)
    {
        // Keep a permanent tombstone so a previous revision cannot become current again.
        int updated = await db.Execute("""
            UPDATE dbo.SafeRecords SET Deleted=1, Ciphertext=NULL WHERE RecordId=@id
                AND Revision=@expected AND Deleted=0
            """, ("@id", id), ("@expected", expected));
        return updated == 1 ? Results.NoContent() : Results.Conflict();
    }

    internal async Task<IResult> Export() => Results.Ok(new Backup(await db.Entries("""
        SELECT RecordId,Revision,Ciphertext FROM dbo.SafeRecords
        WHERE Deleted=0 AND Ciphertext IS NOT NULL ORDER BY RecordId
        """)));

    internal async Task<IResult> Import(Backup backup)
    {
        if (!Contract.Valid(backup))
            return Results.BadRequest();

        return await Database.Run(restore, async target =>
        {
            await target.Execute("DELETE FROM dbo.SafeRestored");
            foreach (var item in backup.Entries)
                await target.Execute("INSERT dbo.SafeRestored VALUES (@id,@revision,@payload)",
                    ("@id", item.Id), ("@revision", item.Revision), ("@payload", item.Ciphertext));
            return Results.NoContent();
        });
    }

    private async Task<Entry?> Resolve(Guid id, bool restored)
    {
        var current = (await db.Read("""
            SELECT RecordId,Revision,Deleted,Digest FROM dbo.SafeRecords WHERE RecordId=@id
            """, r => new Protection(r.GetGuid(0), r.GetInt32(1), r.GetBoolean(2), (byte[])r[3]),
            ("@id", id))).SingleOrDefault();
        if (current is null || current.Deleted)
            return null;

        var entry = restored
            ? await Database.Run(restore, async source => (await source.Entries("""
                SELECT RecordId,Revision,Ciphertext FROM dbo.SafeRestored WHERE RecordId=@id
                """, ("@id", id))).SingleOrDefault())
            : (await db.Entries("""
                SELECT RecordId,Revision,Ciphertext FROM dbo.SafeRecords
                WHERE RecordId=@id AND Ciphertext IS NOT NULL
                """, ("@id", id))).SingleOrDefault();
        return Contract.Matches(current, entry) ? entry : null;
    }

    internal async Task<IResult> Request(Guid id, bool restored)
    {
        var entry = await Resolve(id, restored);
        if (entry is null)
            return Results.Conflict();

        var requestId = Guid.NewGuid();
        await db.Execute("""
            DELETE FROM dbo.SafeRequests WHERE ExpiresUtc <= SYSUTCDATETIME();
            INSERT dbo.SafeRequests VALUES
                (@request,@device,@id,@revision,@restored,0,DATEADD(minute,2,SYSUTCDATETIME()))
            """, ("@request", requestId), ("@device", device), ("@id", id),
            ("@revision", entry.Revision), ("@restored", restored));
        return Results.Ok(new { requestId });
    }

    // Explicit synthetic approval simulates the separate human step. It never releases a payload.
    internal async Task<IResult> Advance(Guid request, bool consume)
    {
        var pending = (await db.Read("""
            SELECT RecordId,Revision,Restored FROM dbo.SafeRequests
            WHERE RequestId=@request AND DeviceId=@device AND Approved=@consume AND ExpiresUtc>SYSUTCDATETIME()
            """, r => new { Id = r.GetGuid(0), Revision = r.GetInt32(1), Restored = r.GetBoolean(2) },
            ("@request", request), ("@device", device), ("@consume", consume))).SingleOrDefault();
        if (pending is null)
            return Results.Conflict();

        var entry = await Resolve(pending.Id, pending.Restored);
        if (entry is null || pending.Revision != entry.Revision)
            return Results.Conflict();

        int changed = await db.Execute(consume
            ? "DELETE FROM dbo.SafeRequests WHERE RequestId=@request AND ExpiresUtc>SYSUTCDATETIME()"
            : "UPDATE dbo.SafeRequests SET Approved=1 WHERE RequestId=@request AND ExpiresUtc>SYSUTCDATETIME()",
            ("@request", request));
        if (changed != 1)
            return Results.Conflict();

        return consume ? Results.Ok(new { entry.Revision, entry.Ciphertext }) : Results.NoContent();
    }
}
