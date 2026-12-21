using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DCMS.Infrastructure.DevelopmentData;

// Keeps a developer's database on the current standard data set (start-api.ps1 passes --ensure-demo-data on every start).
// The version of the data set a database holds is kept as the database's comment. A database without that comment,
// or with an older one, is renamed to <name>_backup_<time> (kept, nothing is deleted) and replaced by a new database
// with the current data set. A database that is up to date only gets the new migrations.
public static class DemoDataUpdate
{
    private const string MarkerPrefix = "dcms-demo-data:";
    private static string Marker => MarkerPrefix + ClinicDataSeeder.DataSetVersion;

    public static async Task EnsureAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DcmsDbContext>();
        var target = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()) { Pooling = false };
        var name = target.Database ?? throw new InvalidOperationException("The connection string names no database.");

        await using var server = await WaitForServerAsync(new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres" }, ct);
        var exists = await ScalarAsync<long>(server, "SELECT count(*) FROM pg_database WHERE datname = @name", name, ct) > 0;
        var version = exists
            ? await ScalarAsync<string?>(server, "SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = @name", name, ct)
            : null;
        if (version == Marker)
        {
            await db.Database.MigrateAsync(ct);
            Console.WriteLine($"Dữ liệu chuẩn bản {ClinicDataSeeder.DataSetVersion}: đã có, không đổi.");
            return;
        }

        string? backup = null;
        if (exists && await HasTablesAsync(target, ct))
        {
            backup = $"{name}_backup_{DateTime.Now:yyyyMMdd_HHmmss}";
            if (backup.Length > 63) backup = backup[^63..];
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(server, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()", name, ct);
            await ExecuteAsync(server, $"ALTER DATABASE {Quote(name)} RENAME TO {Quote(backup)}", null, ct);
            Console.WriteLine($"Dữ liệu chuẩn có bản mới ({ClinicDataSeeder.DataSetVersion}). Database cũ được giữ lại với tên {backup}.");
        }

        try
        {
            await db.Database.MigrateAsync(ct);
            Console.WriteLine(await scope.ServiceProvider.GetRequiredService<ClinicDataSeeder>().SeedAsync(ct));
        }
        catch when (backup != null)
        {
            Console.WriteLine($"Tạo dữ liệu mới thất bại. Dữ liệu cũ vẫn nằm nguyên trong database {backup}.");
            throw;
        }
        if (backup != null) Console.WriteLine($"Khi không cần bản cũ nữa: DROP DATABASE \"{backup}\";");
    }

    // Called by the seeder once the data set is written, so the next start sees the database as up to date.
    public static Task MarkAsync(DcmsDbContext db, CancellationToken ct = default)
    {
        var name = db.Database.GetDbConnection().Database;
        return db.Database.ExecuteSqlRawAsync($"COMMENT ON DATABASE {Quote(name)} IS '{Marker}'", ct);
    }

    private static async Task<bool> HasTablesAsync(NpgsqlConnectionStringBuilder target, CancellationToken ct)
    {
        await using var connection = await OpenAsync(target, ct);
        return await ScalarAsync<bool>(connection,
            "SELECT EXISTS (SELECT 1 FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema'))", null, ct);
    }

    // After Docker stops abruptly PostgreSQL replays and syncs its data directory before it takes connections, which can
    // take minutes; the API waits for it instead of stopping.
    private static async Task<NpgsqlConnection> WaitForServerAsync(NpgsqlConnectionStringBuilder settings, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddMinutes(15);
        var told = false;
        while (true)
        {
            try { return await OpenAsync(settings, ct); }
            catch (Exception ex) when (DateTime.UtcNow < deadline && ex is NpgsqlException { SqlState: "57P03" or null } or TimeoutException)
            {
                if (!told) Console.WriteLine("Đang chờ PostgreSQL khởi động xong (sau khi Docker tắt đột ngột có thể mất vài phút)...");
                told = true;
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(NpgsqlConnectionStringBuilder settings, CancellationToken ct)
    {
        var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, string? name, CancellationToken ct)
    {
        await using var command = Command(connection, sql, name);
        var value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? default! : (T)value;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, string? name, CancellationToken ct)
    {
        await using var command = Command(connection, sql, name);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, string? name)
    {
        var command = new NpgsqlCommand(sql, connection);
        if (name != null) command.Parameters.AddWithValue("name", name);
        return command;
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
