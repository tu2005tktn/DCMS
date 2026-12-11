using DCMS.Api.Features.Authentication;
using DCMS.Application.Features.SystemSettings;
using Microsoft.AspNetCore.Mvc;

namespace DCMS.Api.Features.SystemSettings;

public static class SystemSettingsEndpoints
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static int Actor(HttpContext c) => AuthenticationEndpoints.AccountId(c.User);

    public static void MapSystemSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        MapMaterialCatalog(app);
        MapMaterialPurchases(app);
        // Work/service statistics (docs/specs/WORK-SERVICE-STATISTICS.md); finance.work-statistics.read is checked by the service.
        app.MapGet("/api/work-statistics", async (HttpContext c, DateOnly? from, DateOnly? to, int? branchId, string? q,
                int? page, int? pageSize, Guid? dossierId, DCMS.Application.Features.Treatment.IWorkStatisticsService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(Actor(c), from, to, branchId, q, page ?? 1, pageSize ?? 20, ct, dossierId)))
            .RequireAuthorization().WithTags("Work statistics");
        MapMaterialStock(app);

        // S58 Thiết lập chung (docs/specs/S58-GENERAL-SETTINGS.md); the service checks the ClinicOwner role on every request.
        var settings = app.MapGroup("/api/system-settings/settings").RequireAuthorization().WithTags("S58 Settings");
        MapGeneralSettings(settings);
        // S58 đợt 4 typed catalogs (docs/specs/S58-SUPPLY-CATALOGS.md); literal segments win over {kind} below.
        MapSupply<ProviderInput, ProviderDto>(settings, "providers");
        MapSupply<LabWorkTypeInput, LabWorkTypeDto>(settings, "lab-work-types");
        // DCMS-132: every export needs the list's read access and its own export grant.
        settings.MapGet("/catalogs/medicines/export", async (HttpContext c, string? q, string? status, IMedicineCatalog s,
                ISettingsAccess access, CancellationToken ct) =>
            Results.File(await s.ExportAsync(await ExportGrant(c, access, "medicines", ct), q, status, ct),
                Xlsx, $"danh-muc-thuoc-{DateTime.UtcNow:yyyyMMdd}.xlsx"));
        MapSupply<MedicineInput, MedicineDto>(settings, "medicines");
        MapReferenceCatalogs(app, settings);
    }

    private static async Task<int> ExportGrant(HttpContext c, ISettingsAccess access, string resource, CancellationToken ct)
    {
        var actor = Actor(c);
        await access.RequireAsync(actor, "catalog." + resource + ".export", ct);
        return actor;
    }

    // Material categories and materials.
    private static void MapMaterialCatalog(IEndpointRouteBuilder app)
    {
        var groups = app.MapGroup("/api/system-settings/material-categories").RequireAuthorization().WithTags("System settings");
        groups.MapGet("/", async (HttpContext c, string? q, int? page, int? pageSize, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.CategoriesAsync(Actor(c), q, page ?? 1, pageSize ?? 20, ct)));
        groups.MapGet("/{id:guid}", async (HttpContext c, Guid id, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.CategoryAsync(Actor(c), id, ct)));
        groups.MapPost("/", async (HttpContext c, CreateCategoryRequest r, ISystemCatalogService s, CancellationToken ct) =>
        {
            var result = await s.CreateCategoryAsync(Actor(c), r, ct);
            return Results.Created($"/api/system-settings/material-categories/{result.Id}", result);
        });
        groups.MapPut("/{id:guid}", async (HttpContext c, Guid id, UpdateCategoryRequest r, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateCategoryAsync(Actor(c), id, r, ct)));
        groups.MapDelete("/{id:guid}", async (HttpContext c, Guid id, [FromBody] DeleteCatalogRequest r, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteCategoryAsync(Actor(c), id, r, ct)));

        var items = app.MapGroup("/api/system-settings/materials").RequireAuthorization().WithTags("System settings");
        items.MapGet("/export", async (HttpContext c, string? q, Guid? categoryId, ISystemCatalogService s, ISettingsAccess access, CancellationToken ct) =>
            Results.File(await s.ExportMaterialsAsync(await ExportGrant(c, access, "materials", ct), q, categoryId, ct),
                Xlsx, $"danh-muc-vat-lieu-{DateTime.UtcNow:yyyyMMdd}.xlsx"));
        items.MapGet("/", async (HttpContext c, string? q, Guid? categoryId, int? page, int? pageSize, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.MaterialsAsync(Actor(c), q, categoryId, page ?? 1, pageSize ?? 20, ct)));
        items.MapGet("/{id:guid}", async (HttpContext c, Guid id, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.MaterialAsync(Actor(c), id, ct)));
        items.MapPost("/", async (HttpContext c, CreateMaterialRequest r, ISystemCatalogService s, CancellationToken ct) =>
        {
            var result = await s.CreateMaterialAsync(Actor(c), r, ct);
            return Results.Created($"/api/system-settings/materials/{result.Id}", result);
        });
        items.MapPut("/{id:guid}", async (HttpContext c, Guid id, UpdateMaterialRequest r, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateMaterialAsync(Actor(c), id, r, ct)));
        items.MapDelete("/{id:guid}", async (HttpContext c, Guid id, [FromBody] DeleteCatalogRequest r, ISystemCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteMaterialAsync(Actor(c), id, r, ct)));
    }

    // Purchase log (docs/specs/MATERIAL-PURCHASES.md); the service checks materials.purchases.* per command.
    private static void MapMaterialPurchases(IEndpointRouteBuilder app)
    {
        var purchases = app.MapGroup("/api/system-settings/material-purchases").RequireAuthorization().WithTags("System settings");
        purchases.MapGet("/", async (HttpContext c, string? q, DateOnly? from, DateOnly? to, string? payment, int? page, int? pageSize,
                IMaterialPurchaseService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(Actor(c), q, from, to, payment, page ?? 1, pageSize ?? 20, ct)));
        purchases.MapGet("/{id:guid}", async (HttpContext c, Guid id, IMaterialPurchaseService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(Actor(c), id, ct)));
        purchases.MapPost("/", async (HttpContext c, CreateMaterialPurchaseRequest r, IMaterialPurchaseService s, CancellationToken ct) =>
        {
            var result = await s.CreateAsync(Actor(c), r, ct);
            return Results.Created($"/api/system-settings/material-purchases/{result.Id}", result);
        });
        purchases.MapPut("/{id:guid}", async (HttpContext c, Guid id, UpdateMaterialPurchaseRequest r, IMaterialPurchaseService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(Actor(c), id, r, ct)));
        purchases.MapDelete("/{id:guid}", async (HttpContext c, Guid id, [FromBody] DeleteCatalogRequest r, IMaterialPurchaseService s, CancellationToken ct) =>
            Results.Ok(await s.DeleteAsync(Actor(c), id, r, ct)));
    }

    // Stock/history use materials.stock.read / materials.usage.read; the available picker keeps catalog.materials.read.
    private static void MapMaterialStock(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/system-settings/material-stock", async (HttpContext c, string? q, int? page, int? pageSize,
                IMaterialStockService s, CancellationToken ct) =>
            Results.Ok(await s.StockAsync(Actor(c), q, page ?? 1, pageSize ?? 20, ct)))
            .RequireAuthorization().WithTags("System settings");
        app.MapGet("/api/system-settings/material-stock/available", async (HttpContext c, string? q, int? page, int? pageSize,
                IMaterialStockService s, CancellationToken ct) =>
            Results.Ok(await s.AvailableAsync(Actor(c), q, page ?? 1, pageSize ?? 20, ct)))
            .RequireAuthorization().WithTags("System settings");
        app.MapGet("/api/system-settings/material-usage", async (HttpContext c, Guid? materialId, Guid? activityId, string? q,
                DateOnly? from, DateOnly? to, int? page, int? pageSize, IMaterialStockService s, CancellationToken ct) =>
            Results.Ok(await s.UsageAsync(Actor(c), materialId, activityId, q, from, to, page ?? 1, pageSize ?? 20, ct)))
            .RequireAuthorization().WithTags("System settings");
    }

    private static void MapGeneralSettings(RouteGroupBuilder settings)
    {
        settings.MapGet("/capabilities", async (HttpContext c, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.CapabilitiesAsync(Actor(c), ct)));
        settings.MapGet("/general", async (HttpContext c, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(Actor(c), ct)));
        settings.MapPost("/general/preview", async (HttpContext c, PreviewGeneralRequest r, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.PreviewAsync(Actor(c), r, ct)));
        settings.MapPut("/general", async (HttpContext c, SaveGeneralRequest r, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.SaveAsync(Actor(c), r, ct)));
        settings.MapGet("/general/history", async (HttpContext c, int? page, int? pageSize, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.HistoryAsync(Actor(c), page ?? 1, pageSize ?? 20, ct)));
        settings.MapPost("/general/restore-preview", async (HttpContext c, RestorePreviewRequest r, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.RestorePreviewAsync(Actor(c), r, ct)));
        settings.MapPost("/general/restore", async (HttpContext c, RestoreGeneralRequest r, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.RestoreAsync(Actor(c), r, ct)));
        // DCMS-122 patient code sequence: forward-only, separate from the general payload.
        settings.MapGet("/patient-code-sequence", async (HttpContext c, IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.SequenceAsync(Actor(c), ct)));
        settings.MapPost("/patient-code-sequence/preview", async (HttpContext c, PatientCodeSequencePreviewRequest r,
                IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.SequencePreviewAsync(Actor(c), r, ct)));
        settings.MapPut("/patient-code-sequence", async (HttpContext c, UpdatePatientCodeSequenceRequest r,
                IGeneralSettingsService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateSequenceAsync(Actor(c), r, ct)));
    }

    // Typed supply catalogs: providers, lab work types, medicines.
    private static void MapSupply<TInput, TDto>(RouteGroupBuilder settings, string resource) where TInput : class where TDto : class
    {
        var g = settings.MapGroup($"/catalogs/{resource}");
        g.MapGet("/", async (HttpContext c, string? q, string? status, string? type, int? page, int? pageSize,
                ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(Actor(c), q, status, type, page ?? 1, pageSize ?? 20, ct)));
        g.MapGet("/{id:guid}", async (HttpContext c, Guid id, ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(Actor(c), id, ct)));
        g.MapPost("/", async (HttpContext c, CreateSupplyRequest<TInput> r, ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Created($"/api/system-settings/settings/catalogs/{resource}", await s.CreateAsync(Actor(c), r, ct)));
        g.MapPut("/{id:guid}", async (HttpContext c, Guid id, UpdateSupplyRequest<TInput> r, ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(Actor(c), id, r, ct)));
        g.MapPost("/{id:guid}/state-preview", async (HttpContext c, Guid id, ReferenceStatePreviewRequest r,
                ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.StatePreviewAsync(Actor(c), id, r, ct)));
        g.MapPost("/{id:guid}/state", async (HttpContext c, Guid id, ReferenceStateRequest r, ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.SetStateAsync(Actor(c), id, r, ct)));
        g.MapGet("/{id:guid}/history", async (HttpContext c, Guid id, ISupplyCatalog<TInput, TDto> s, CancellationToken ct) =>
            Results.Ok(await s.HistoryAsync(Actor(c), id, ct)));
    }

    // S58 danh mục tham chiếu (docs/specs/S58-REFERENCE-CATALOGS.md).
    private static void MapReferenceCatalogs(IEndpointRouteBuilder app, RouteGroupBuilder settings)
    {
        var catalogs = settings.MapGroup("/catalogs/{kind}");
        catalogs.MapGet("/", async (HttpContext c, string kind, string? q, string? status, int? page, int? pageSize,
                IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(Actor(c), kind, q, status, page ?? 1, pageSize ?? 20, ct)));
        catalogs.MapGet("/{id:guid}", async (HttpContext c, string kind, Guid id, IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.GetAsync(Actor(c), kind, id, ct)));
        catalogs.MapPost("/", async (HttpContext c, string kind, CreateReferenceRequest r, IReferenceCatalogService s, CancellationToken ct) =>
        {
            var result = await s.CreateAsync(Actor(c), kind, r, ct);
            return Results.Created($"/api/system-settings/settings/catalogs/{kind}/{result.Id}", result);
        });
        catalogs.MapPut("/{id:guid}", async (HttpContext c, string kind, Guid id, UpdateReferenceRequest r,
                IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.UpdateAsync(Actor(c), kind, id, r, ct)));
        catalogs.MapPost("/{id:guid}/state-preview", async (HttpContext c, string kind, Guid id, ReferenceStatePreviewRequest r,
                IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.StatePreviewAsync(Actor(c), kind, id, r, ct)));
        catalogs.MapPost("/{id:guid}/state", async (HttpContext c, string kind, Guid id, ReferenceStateRequest r,
                IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.SetStateAsync(Actor(c), kind, id, r, ct)));
        catalogs.MapGet("/{id:guid}/history", async (HttpContext c, string kind, Guid id, IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.HistoryAsync(Actor(c), kind, id, ct)));
        app.MapGet("/api/system-settings/reference-options", async (HttpContext c, string? kind, string? search,
                IReferenceCatalogService s, CancellationToken ct) =>
            Results.Ok(await s.OptionsAsync(Actor(c), kind, search, ct)))
            .RequireAuthorization().WithTags("S58 Settings");
    }
}
