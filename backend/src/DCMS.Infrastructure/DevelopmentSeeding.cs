using DCMS.Infrastructure.DevelopmentData;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DCMS.Infrastructure;

// Development database commands of the API host (infrastructure/scripts/start-api.ps1, the compose "tools" profile).
// The data itself is in DevelopmentData/; this class only registers and orders the commands.
public static class DevelopmentSeeding
{
    public static IServiceCollection AddDevelopmentSeeders(this IServiceCollection services)
    {
        services.AddScoped<ClinicDataSeeder>();
        services.AddScoped<DevelopmentAccessGroupSeeder>();
        return services;
    }

    // Runs the database commands found in args and returns true, so the host stops instead of serving requests;
    // returns false when args hold none. Commands touch the database, so they are refused outside Development.
    //   --reset-database <name>   DELETES the whole database and recreates it empty; <name> must be the connected one
    //   --migrate                 apply migrations
    //   --seed-demo               the standard clinic data set; writes nothing when the database already holds data
    //   --seed-access-groups      access groups only (docs/specs/PERMISSION-MATRIX-SEED.md)
    //   --ensure-demo-data        start-api.ps1 on a normal start: bring the database to the current standard data set
    //                             (DemoDataUpdate), then keep running and serve requests. Must be the last argument.
    public static async Task<bool> RunCommandAsync(IServiceProvider services, string[] args, bool isDevelopment)
    {
        var reset = Array.IndexOf(args, "--reset-database");
        var migrate = args.Contains("--migrate");
        var demo = args.Contains("--seed-demo");
        var groups = args.Contains("--seed-access-groups");
        var ensure = args.Contains("--ensure-demo-data");
        if (!(reset >= 0 || migrate || demo || groups || ensure)) return false;
        if (!isDevelopment) throw new InvalidOperationException("Development database commands require Development environment.");
        if (ensure && !(reset >= 0 || migrate || demo || groups))
        {
            await DemoDataUpdate.EnsureAsync(services);
            return false;
        }

        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<DcmsDbContext>();
        var seeder = provider.GetRequiredService<ClinicDataSeeder>();

        if (reset >= 0)
        {
            await DevelopmentDatabaseReset.RunAsync(db, args.ElementAtOrDefault(reset + 1));
            Console.WriteLine("Đã xóa toàn bộ dữ liệu cũ và tạo lại database trống.");
        }
        else if (migrate) await db.Database.MigrateAsync();
        if (demo) Console.WriteLine(await seeder.SeedAsync());
        else if (groups) Console.WriteLine(await provider.GetRequiredService<DevelopmentAccessGroupSeeder>().SeedAsync());
        return true;
    }
}
