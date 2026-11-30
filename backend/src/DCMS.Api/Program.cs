using DCMS.Api.Features.Health;
using DCMS.Api.Features.Reception;
using DCMS.Api.Features.Scheduling;
using DCMS.Api.Features.Appointments;
using DCMS.Api.Features.Notifications;
using DCMS.Api.Features.Realtime;
using DCMS.Infrastructure;
using System.Security.Claims;
using System.Text;
using DCMS.Api.Common;
using DCMS.Api.Features.Accounts;
using DCMS.Api.Features.Authentication;
using DCMS.Api.Features.PatientLinks;
using DCMS.Api.Features.Patients;
using DCMS.Api.Features.Treatment;
using DCMS.Infrastructure.Features.Notifications;
using DCMS.Infrastructure.Features.PatientLinks;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.Notifications;
using DCMS.Domain.Features.Accounts;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddSingleton<DCMS.Api.Features.Finance.TreatmentPayOsGateway>();
builder.Services.AddHostedService<DCMS.Api.Features.Finance.TreatmentPayOsWorker>();
builder.Services.AddOpenApi();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "DCMS",
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"] ?? "DCMS.Web",
        ValidateLifetime = true, ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.Zero,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:SigningKey"] ?? "")),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256], NameClaimType = "sub", RoleClaimType = ClaimTypes.Role
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            if (!int.TryParse(context.Principal?.FindFirstValue("sub"), out var accountId)
                || !Guid.TryParse(context.Principal?.FindFirstValue("sid"), out var sessionId))
            { context.Fail("Invalid session"); return; }
            var service = context.HttpContext.RequestServices.GetRequiredService<IAuthenticationService>();
            var current = await service.ValidateSessionAsync(accountId, sessionId, context.HttpContext.RequestAborted,
                SessionActivity.IsInteractive(context.HttpContext.Request));
            if (current == null) { context.Fail("Unavailable account or session"); return; }
            // Trust current database roles, never a stale JWT role claim.
            var identity = new ClaimsIdentity([
                new Claim("sub", accountId.ToString()), new Claim("sid", sessionId.ToString()),
                .. current.EffectiveRoles.Select(role => new Claim(ClaimTypes.Role, role)),
                .. current.Permissions.Select(permission => new Claim("permission",permission))
            ], "CurrentSession", "sub", ClaimTypes.Role);
            context.Principal = new ClaimsPrincipal(identity);
            context.HttpContext.Items["CurrentUser"] = current;
        },
        OnChallenge = async context =>
        {
            context.HandleResponse();
            context.Response.StatusCode = 401;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await context.Response.WriteAsJsonAsync(SystemMessages.Get("MSG06"));
        },
        OnForbidden = context =>
        {
            context.Response.StatusCode = 403;
            return context.Response.WriteAsJsonAsync(SystemMessages.Get("MSG05"));
        },
        // S26+ — SignalR browser client không gửi Authorization header tuỳ ý được; cho phép
        // negotiate kèm ?access_token=... (chỉ khi path là /hubs/*).
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    // Staff permissions in the session are already resolved from the DB: role defaults for the owner and
    // unassigned staff, exactly the group's grants for staff in an access group (ALL-SCREENS-DYNAMIC-PERMISSIONS 19/11/2026).
    .AddPolicy("ManageAccounts", policy => policy.RequireAssertion(c => c.User.IsInRole(AccountRoles.Admin)
        || c.User.HasClaim(x => x.Type == "permission" && x.Value.StartsWith("accounts."))))
    // Guest is effective for every public account (Patient inherits it) and never for staff.
    .AddPolicy(PatientLinkEndpoints.PublicAccountPolicy, policy => policy.RequireRole(AccountRoles.Guest))
    .AddPolicy(PatientLinkEndpoints.VerifyPolicy, policy => policy.RequireAssertion(c => c.User.HasClaim("permission","patient-links.read") || c.User.HasClaim("permission","patient-links.verify")))
    // S05/S06: Admin has no default patient access (GBR-026); Clinic Owner reads through effective Dentist.
    .AddPolicy(PatientEndpoints.ReadPolicy, policy => policy.RequireClaim("permission","patients.read"))
    .AddPolicy(PatientEndpoints.ManagePolicy, policy => policy.RequireClaim("permission","patients.manage"))
    .AddPolicy(PatientEndpoints.CreatePolicy, policy => policy.RequireAssertion(c => c.User.HasClaim("permission","patients.manage") || c.User.HasClaim("permission","patients.create")))
    .AddPolicy(PatientEndpoints.UpdatePolicy, policy => policy.RequireAssertion(c => c.User.HasClaim("permission","patients.manage") || c.User.HasClaim("permission","patients.update")))
    .AddPolicy(PatientEndpoints.ArchivePolicy, policy => policy.RequireAssertion(c => c.User.HasClaim("permission","patients.manage") || c.User.HasClaim("permission","patients.archive")))
    .AddPolicy(TreatmentEndpoints.DentistPolicy, policy => policy.RequireAssertion(c => c.User.IsInRole(AccountRoles.Dentist)
        || c.User.HasClaim(x => x.Type == "permission" && x.Value.StartsWith("treatment."))));

var webOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy("WebDevelopment", policy =>
    policy.WithOrigins(webOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

// S26+ — SignalR + notification. Đăng ký trước Build() để hub có thể inject.
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});
builder.Services.AddScoped<INotificationStore, EfNotificationStore>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<DCMS.Api.Features.Settings.ScreenPermissionScope>();
builder.Services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();
builder.Services.AddHostedService<AppointmentNotificationWorker>();

var app = builder.Build();

// StaffBranchAccessor: hub join group staff:branch:{id} cho staff user. Cấu hình SAU Build()
// vì cần app.Services.
StaffBranchAccessor.Configure((accountId, context) =>
    StaffBranchResolver.ResolveAsync(accountId, context, app.Services));

if (args.Contains("--migrate") || args.Contains("--seed-demo"))
{
    if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Development database commands require Development environment.");
    using var scope = app.Services.CreateScope();
    if (args.Contains("--migrate")) await scope.ServiceProvider.GetRequiredService<DcmsDbContext>().Database.MigrateAsync();
    if (args.Contains("--seed-demo"))
    {
        await scope.ServiceProvider.GetRequiredService<DevelopmentAccountSeeder>().SeedAsync();
        Console.WriteLine(await scope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.SystemSettings.DevelopmentMedicineSeeder>().SeedAsync());
        await scope.ServiceProvider.GetRequiredService<DevelopmentPatientLinkSeeder>().SeedAsync();
        await scope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Scheduling.DevelopmentSchedulingSeeder>().SeedAsync();
        // Access groups need the branch memberships seeded just above (docs/specs/PERMISSION-MATRIX-SEED.md).
        Console.WriteLine(await scope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Settings.DevelopmentAccessGroupSeeder>().SeedAsync());
        await scope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Appointments.DevelopmentAppointmentSeeder>().SeedAsync();
        Console.WriteLine(await scope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Prescriptions.DevelopmentPrescriptionSeeder>().SeedAsync());
    }
    return;
}

if (args.Contains("--seed-clinic-medicines"))
{
    if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Development database commands require Development environment.");
    using var medicineScope = app.Services.CreateScope();
    Console.WriteLine(await medicineScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.SystemSettings.DevelopmentMedicineSeeder>().SeedAsync());
    return;
}

// Dynamic permissions from docs/specs/PERMISSION-MATRIX-SEED.md: one access group per staff role, demo staff assigned.
if (args.Contains("--seed-access-groups"))
{
    if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Development database commands require Development environment.");
    using var accessScope = app.Services.CreateScope();
    Console.WriteLine(await accessScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Settings.DevelopmentAccessGroupSeeder>().SeedAsync());
    return;
}

if (args.Contains("--seed-clinic-catalog"))
{
    if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Development database commands require Development environment.");
    using var catalogScope = app.Services.CreateScope();
    Console.WriteLine(await catalogScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.Treatment.DevelopmentTreatmentCatalogSeeder>().SeedAsync(args.Contains("--refresh")));
    Console.WriteLine(await catalogScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.SystemSettings.DevelopmentMaterialSeeder>().SeedAsync());
    Console.WriteLine(await catalogScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.SystemSettings.DevelopmentLabSeeder>().SeedAsync());
    Console.WriteLine(await catalogScope.ServiceProvider.GetRequiredService<DCMS.Infrastructure.Features.SystemSettings.DevelopmentMedicineSeeder>().SeedAsync());
    return;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseCors("WebDevelopment");
app.UseMiddleware<BusinessErrorMiddleware>();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<DCMS.Api.Features.Settings.ScreenPermissionMiddleware>();
app.MapHealthEndpoints();
app.MapAuthenticationEndpoints();
app.MapRecoveryEndpoints();
app.MapAccountEndpoints();
DCMS.Api.Features.Settings.SettingsEndpoints.MapSettingsEndpoints(app);
DCMS.Api.Features.Prescriptions.PrescriptionEndpoints.MapPrescriptionEndpoints(app);
app.MapPatientLinkEndpoints();
DCMS.Api.Features.FamilyMembers.FamilyMemberEndpoints.MapFamilyMemberEndpoints(app);
DCMS.Api.Features.FamilyMembers.FamilyRecordEndpoints.MapFamilyRecordEndpoints(app);
app.MapPatientEndpoints();
app.MapTreatmentEndpoints();
DCMS.Api.Features.Finance.FinanceStatisticsEndpoints.MapFinanceStatisticsEndpoints(app);
DCMS.Api.Features.Finance.TreatmentPaymentEndpoints.MapTreatmentPaymentEndpoints(app);
DCMS.Api.Features.Finance.TreatmentPayOsEndpoints.MapWebhook(app);
DCMS.Api.Features.Treatment.ItemPlanEndpoints.MapItemPlanEndpoints(app);
DCMS.Api.Features.SystemSettings.SystemSettingsEndpoints.MapSystemSettingsEndpoints(app);
app.MapClinicalWorkEndpoints();
app.MapSchedulingEndpoints();
app.MapAppointmentEndpoints();
app.MapReceptionEndpoints();
DCMS.Api.Features.Examinations.ExaminationEndpoints.MapExaminationEndpoints(app);
app.MapAppointmentQueryEndpoints();
app.MapSupportRequestEndpoints();
app.MapNotificationEndpoints();
// S26+ SignalR: hub + test endpoint (chỉ Dev).
app.MapHub<NotificationsHub>("/hubs/notifications");
app.MapRealtimeEndpoints(isDevelopment: app.Environment.IsDevelopment());
app.MapDevelopmentRecoveryEndpoints();

app.Run();

public partial class Program { }
