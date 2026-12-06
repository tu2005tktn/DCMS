namespace DCMS.Api.Features.Authentication;

/// <summary>
/// Decides whether an authenticated request counts as user activity for the idle sign-out
/// ("Tự đăng xuất khi không thao tác", docs/specs/SESSION-IDLE-TIMEOUT.vi.md). Background traffic that apps send on a
/// timer (session check, notification polling, realtime hub, push device registration, sign-out) never keeps a session alive.
/// </summary>
public static class SessionActivity
{
    public static bool IsInteractive(HttpRequest request)
    {
        var path = request.Path;
        if (path.StartsWithSegments("/hubs")) return false;
        if (path.StartsWithSegments("/api/auth/me") || path.StartsWithSegments("/api/auth/session")
            || path.StartsWithSegments("/api/auth/sign-out")) return false;
        if (path.StartsWithSegments("/api/notifications")
            && (HttpMethods.IsGet(request.Method) || path.StartsWithSegments("/api/notifications/devices"))) return false;
        return true;
    }
}
