using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Features.Appointments;
using DCMS.Infrastructure.Features.PatientLinks;
using DCMS.Infrastructure.Features.Prescriptions;
using DCMS.Infrastructure.Features.Scheduling;
using DCMS.Infrastructure.Features.SystemSettings;
using DCMS.Infrastructure.Features.Treatment;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DCMS.Infrastructure;

// Development database commands of the API host (infrastructure/scripts/start-api.ps1, the compose "tools" profile).
// Each seeder lives in the folder of the feature whose data it creates; this class only registers and orders them.
public static class DevelopmentSeeding
{
    public static IServiceCollection AddDevelopmentSeeders(this IServiceCollection services)
    {
        services.AddScoped<DevelopmentAccountSeeder>();
        services.AddScoped<DevelopmentPatientLinkSeeder>();
        services.AddScoped<DevelopmentSchedulingSeeder>();
        services.AddScoped<DevelopmentAppointmentSeeder>();
        services.AddScoped<DevelopmentTreatmentCatalogSeeder>();
        services.AddScoped<DevelopmentMaterialSeeder>();
        services.AddScoped<DevelopmentLabSeeder>();
        services.AddScoped<DevelopmentMedicineSeeder>();
        services.AddScoped<DevelopmentPrescriptionSeeder>();
        services.AddScoped<DevelopmentAccessGroupSeeder>();
        return services;
    }

    // Runs the first database command found in args and returns true, so the host stops instead of serving requests;
    // returns false when args hold none. Commands touch the database, so they are refused outside Development.
    //   --migrate and/or --seed-demo   apply migrations, then the demo accounts, schedules, access groups, bookings...
    //   --seed-clinic-medicines        the clinic's medicine list only
    //   --seed-access-groups           access groups only (docs/specs/PERMISSION-MATRIX-SEED.md)
    //   --seed-clinic-catalog          services and treatment plans, materials, labs, medicines (--refresh rewrites plans)
    public static async Task<bool> RunCommandAsync(IServiceProvider services, string[] args, bool isDevelopment)
    {
        var migrate = args.Contains("--migrate");
        var demo = args.Contains("--seed-demo");
        var medicines = args.Contains("--seed-clinic-medicines");
        var accessGroups = args.Contains("--seed-access-groups");
        var catalog = args.Contains("--seed-clinic-catalog");
        if (!(migrate || demo || medicines || accessGroups || catalog)) return false;
        if (!isDevelopment) throw new InvalidOperationException("Development database commands require Development environment.");

        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        T Seeder<T>() where T : notnull => provider.GetRequiredService<T>();

        if (migrate || demo)
        {
            if (migrate) await Seeder<DcmsDbContext>().Database.MigrateAsync();
            if (demo)
            {
                await Seeder<DevelopmentAccountSeeder>().SeedAsync();
                Console.WriteLine(await Seeder<DevelopmentMedicineSeeder>().SeedAsync());
                await Seeder<DevelopmentPatientLinkSeeder>().SeedAsync();
                await Seeder<DevelopmentSchedulingSeeder>().SeedAsync();
                // Access groups need the branch memberships seeded just above.
                Console.WriteLine(await Seeder<DevelopmentAccessGroupSeeder>().SeedAsync());
                await Seeder<DevelopmentAppointmentSeeder>().SeedAsync();
                Console.WriteLine(await Seeder<DevelopmentPrescriptionSeeder>().SeedAsync());
            }
        }
        else if (medicines)
            Console.WriteLine(await Seeder<DevelopmentMedicineSeeder>().SeedAsync());
        else if (accessGroups)
            Console.WriteLine(await Seeder<DevelopmentAccessGroupSeeder>().SeedAsync());
        else
        {
            Console.WriteLine(await Seeder<DevelopmentTreatmentCatalogSeeder>().SeedAsync(args.Contains("--refresh")));
            Console.WriteLine(await Seeder<DevelopmentMaterialSeeder>().SeedAsync());
            Console.WriteLine(await Seeder<DevelopmentLabSeeder>().SeedAsync());
            Console.WriteLine(await Seeder<DevelopmentMedicineSeeder>().SeedAsync());
        }
        return true;
    }
}
