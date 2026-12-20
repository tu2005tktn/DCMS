using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DCMS.Infrastructure.DevelopmentData;

// Deletes the whole database and creates it again empty with every migration applied. There is no undo.
// The caller names the database it means to erase, so a wrong connection string cannot wipe another one.
public static class DevelopmentDatabaseReset
{
    public static void EnsureTarget(DcmsDbContext db, string? expectedDatabase)
    {
        var actual = db.Database.GetDbConnection().Database;
        if (string.IsNullOrWhiteSpace(expectedDatabase) || !string.Equals(expectedDatabase, actual, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"--reset-database must name the connected database ({actual}), e.g. --reset-database {actual}. Nothing was deleted.");
    }

    public static async Task RunAsync(DcmsDbContext db, string? expectedDatabase, CancellationToken ct = default)
    {
        EnsureTarget(db, expectedDatabase);
        await db.Database.EnsureDeletedAsync(ct);
        // Pooled connections to the dropped database are dead.
        NpgsqlConnection.ClearAllPools();
        await db.Database.MigrateAsync(ct);
    }
}
