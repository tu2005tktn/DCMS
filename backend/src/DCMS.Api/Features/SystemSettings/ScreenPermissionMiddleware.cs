using System.Text.Json;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Application.Features.SystemSettings;

namespace DCMS.Api.Features.SystemSettings;

public sealed class ScreenPermissionMiddleware(RequestDelegate next)
{
    // Endpoints bind JSON names case-insensitively and keep the last duplicate; read the body the same way,
    // otherwise "BranchId" or "Kind" would reach the service without being checked here.
    private static JsonElement? Property(JsonDocument? body, string name)
    {
        if (body?.RootElement.ValueKind != JsonValueKind.Object) return null;
        JsonElement? found = null;
        foreach (var property in body.RootElement.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) found = property.Value;
        return found;
    }

    public async Task InvokeAsync(HttpContext context, ISettingsAccess access, ScreenPermissionScope scope)
    {
        if (context.Items["CurrentUser"] is not CurrentUser { AccountType: "Staff" } actor || context.GetEndpoint() is not RouteEndpoint endpoint) { await next(context); return; }
        JsonDocument? body = null;
        try {
            if (context.Request.HasJsonContentType()) {
                if (context.Request.ContentLength > 4 * 1024 * 1024) throw new BusinessException(400, SystemMessages.Get("MSG04"));
                context.Request.EnableBuffering(65536, 4 * 1024 * 1024);
                try { body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted); }
                // An empty body is fine; anything else that cannot be read here (bad JSON, another charset) must not pass unchecked.
                catch (JsonException) { if (context.Request.Body.Length > 0) throw new BusinessException(400, SystemMessages.Get("MSG04")); }
                catch (IOException) { throw new BusinessException(400, SystemMessages.Get("MSG04")); }
                finally { context.Request.Body.Position = 0; }
            }
            var values = context.Request.RouteValues.ToDictionary(x => x.Key, x => x.Value?.ToString());
            var kind = Property(body, "kind") is { ValueKind: JsonValueKind.String } draftKind ? draftKind.GetString() : null;
            var rule = ScreenEndpointPermissions.Resolve(endpoint.RoutePattern.RawText ?? "", context.Request.Method, values, kind);
            if (rule == null) throw new BusinessException(403, SystemMessages.Get("MSG05"));
            if (rule.Baseline == null && !rule.AnyOf.Any(actor.Permissions.Contains)) throw new BusinessException(403, SystemMessages.Get("MSG05"));
            if ((endpoint.RoutePattern.RawText ?? "").EndsWith("/change-appointment") && body?.RootElement.ValueKind == JsonValueKind.Object) {
                var permission = Property(body, "newStartAt") is { } newStart && newStart.ValueKind != JsonValueKind.Null ? "appointments.reschedule" : "appointments.cancel";
                if (!actor.Permissions.Contains(permission)) throw new BusinessException(403, SystemMessages.Get("MSG05"));
            }
            if (rule.Baseline == null) await scope.EnforceAsync(actor.Id, context, body?.RootElement, context.RequestAborted);
            await next(context);
        } finally { body?.Dispose(); }
    }
}
