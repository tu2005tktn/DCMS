using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.SystemSettings;

namespace DCMS.Api.Features.SystemSettings;

// Reads which branch a request targets (body, route, query, or the record behind a route id) and rejects it with
// MSG05 when that branch is outside the staff member's granted branches. Record lookups go through IBranchScopeLookup.
public sealed class ScreenPermissionScope(IBranchScopeLookup lookup, ISettingsAccess access)
{
    public async Task EnforceAsync(int actor, HttpContext http, JsonElement? body, CancellationToken ct)
    {
        var state = await access.ResolveAsync(actor, ct);
        var path = http.Request.Path.Value ?? "";
        if (!state.Assigned || state.Owner || path.StartsWith("/api/system-settings") || path.StartsWith("/api/accounts") || path.StartsWith("/api/notifications") || path.StartsWith("/api/patient-link-reviews")) return;
        var branches = new HashSet<int>();
        void Branch(JsonElement value) {
            if (value.ValueKind == JsonValueKind.Object) foreach (var property in value.EnumerateObject()) {
                if (property.Name.Equals("branchId", StringComparison.OrdinalIgnoreCase) && int.TryParse(property.Value.ToString(), out var branch) && branch > 0) branches.Add(branch);
                else if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) Branch(property.Value);
            }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Branch(item);
        }
        if (body is { } json) Branch(json);
        if (int.TryParse(http.Request.RouteValues["branchId"]?.ToString() ?? http.Request.Query["branchId"].FirstOrDefault(), out var selected) && selected > 0) branches.Add(selected);
        async Task AddBranch(Task<int?> query) { if (await query is { } branch) branches.Add(branch); }
        if (Guid.TryParse(http.Request.RouteValues["visitId"]?.ToString(), out var visit))
            await AddBranch(lookup.VisitBranchAsync(visit, ct));
        if (Guid.TryParse(http.Request.RouteValues["dossierId"]?.ToString(), out var dossier))
            await AddBranch(lookup.DossierBranchAsync(dossier, ct));
        if (Guid.TryParse(http.Request.RouteValues["id"]?.ToString(), out var id)) {
            if (path.StartsWith("/api/appointments/")) await AddBranch(lookup.AppointmentBranchAsync(id, ct));
            if (path.StartsWith("/api/treatment-templates/")) await AddBranch(lookup.TreatmentTemplateBranchAsync(id, ct));
            if (path.StartsWith("/api/care-tasks/")) await AddBranch(lookup.CareTaskBranchAsync(id, ct));
        }
        if (http.Request.RouteValues["code"] is { } code && path.StartsWith("/api/appointments/")) {
            Guid.TryParse(code.ToString(), out var appointmentId);
            await AddBranch(lookup.AppointmentBranchByCodeAsync(code.ToString()!, appointmentId, ct));
        }
        if (int.TryParse(http.Request.RouteValues["serviceId"]?.ToString(), out var service))
            await AddBranch(lookup.ServiceBranchAsync(service, ct));
        if (branches.Any(branch => !state.BranchIds.Contains(branch))) throw new BusinessException(403, SystemMessages.Get("MSG05"));
        if (http.Request.Method == "DELETE" && Guid.TryParse(http.Request.RouteValues["rowId"]?.ToString(), out var rowId)) {
            var kind = await lookup.SheetDraftKindAsync(rowId, ct);
            if (kind != null && !state.Permissions.Contains(kind.Equals("actual", StringComparison.OrdinalIgnoreCase) ? "treatment.actuals.delete" : "treatment.items.delete")) throw new BusinessException(403, SystemMessages.Get("MSG05"));
        }
    }
}
