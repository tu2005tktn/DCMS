using DCMS.Application.Common;

namespace DCMS.Application.Features.Authentication;

public sealed record SignInRequest(string UserName, string Password, string? DeviceLabel = null);
public sealed record CurrentUser(int Id, string UserName, string FullName, string AccountType,
    string[] Roles, string[] EffectiveRoles, string[] Permissions, bool HasVerifiedPatientLink = false,
    string? PhoneNumber = null, string? Email = null, bool AccessAssigned = false, string? AccessGroupName = null);
public sealed record SignInResponse(string AccessToken, DateTimeOffset ExpiresAt, CurrentUser User,
    string RefreshToken, Guid SessionId);
public sealed record RefreshRequest(string RefreshToken);
public sealed record RefreshResponse(string AccessToken, DateTimeOffset ExpiresAt, string RefreshToken, Guid SessionId);
public sealed record CredentialPolicy(int RequiredLength, bool RequireDigit, bool RequireLowercase,
    bool RequireUppercase, bool RequireNonAlphanumeric, int SessionMinutes, int MaximumLength = 256);
public sealed record RegisterRequest(string? FullName, string? PhoneNumber, string? Email, string? Password, string? ConfirmPassword);
public sealed record RegisterResponse(int AccountId, string PhoneNumber, SystemMessage Notification);
public sealed record GoogleSignInRequest(string IdToken, string? DeviceLabel = null);
public sealed record GooglePublicConfig(bool Enabled, string? ClientId);
public sealed record GoogleIdentity(string Subject, string Email, string FullName);

public interface IGoogleTokenVerifier
{
    Task<GoogleIdentity> VerifyAsync(string idToken, CancellationToken ct);
}

public interface IGoogleAuthenticationService
{
    Task<SignInResponse> SignInAsync(GoogleSignInRequest request, CancellationToken ct);
}

public interface IRegistrationService
{
    Task<RegisterResponse> RegisterAsync(RegisterRequest request, CancellationToken ct);
}

public interface IAuthenticationService
{
    Task<SignInResponse> SignInAsync(SignInRequest request, CancellationToken ct);
    Task<SignInResponse> CreateSessionAsync(int accountId, string? deviceLabel, string auditAction, CancellationToken ct);
    /// <param name="interactive">The request is a user action (not background polling); refreshes the idle clock of customer sessions.</param>
    Task<CurrentUser?> ValidateSessionAsync(int accountId, Guid sessionId, CancellationToken ct, bool interactive = false);
    Task SignOutAsync(int accountId, Guid sessionId, CancellationToken ct);
    /// <summary>
    /// Đổi refresh token → access token mới. Rotation: refresh cũ bị thu hồi và thay bằng
    /// refresh mới. Nếu refresh cũ đã REVOKED/REPLACED (reuse detection) → toàn bộ chain
    /// bị thu hồi, trả 401.
    /// </summary>
    Task<RefreshResponse> RefreshAsync(RefreshRequest request, CancellationToken ct);
}
