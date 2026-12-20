using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Authentication;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace DCMS.Infrastructure.Features.Authentication;

public sealed class AuthenticationService(DcmsDbContext db, UserManager<ApplicationUser> users,
    IOptions<JwtSettings> settings, DCMS.Application.Features.SystemSettings.ISettingsAccess settingsAccess,
    StaffIdleService staffIdle, TimeProvider clock) : IAuthenticationService
{
    public async Task<SignInResponse> SignInAsync(SignInRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.UserName)
            || string.IsNullOrEmpty(request.Password) || request.Password.Length > 256) DenySignIn();
        var identifier = request.UserName.Trim();
        var user = await users.FindByNameAsync(identifier);
        if (user == null)
        {
            var normalizedEmail = users.NormalizeEmail(identifier);
            // Only an unambiguous Public email match may authenticate; keep the database uniqueness contract.
            var matches = await db.Users.Where(value => value.AccountType == "Public" && value.Email != null && value.Email.ToUpper() == normalizedEmail)
                .Take(2).ToArrayAsync(ct);
            if (matches.Length == 1) user = matches[0];
        }
        if (user == null || !user.IsActive || await users.IsLockedOutAsync(user)
            || !await users.CheckPasswordAsync(user, request.Password)) DenySignIn();
        return await CreateSessionAsync(user!.Id, request.DeviceLabel, "SignIn", ct);
    }

    public async Task<SignInResponse> CreateSessionAsync(int accountId, string? deviceLabel, string auditAction, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await db.LockAccountAsync(accountId, ct);
        if (user == null || !user.IsActive || await users.IsLockedOutAsync(user)) DenySignIn();
        var current = await CurrentAsync(user!, ct);
        if (current == null) DenySignIn();
        var now = clock.GetUtcNow();
        var accessExpires = now.AddMinutes(settings.Value.AccessTokenMinutes);
        var refreshExpires = now.AddDays(settings.Value.RefreshTokenDays);
        var session = new AuthSession
        {
            Id = Guid.NewGuid(), AccountId = user!.Id,
            DeviceLabel = NormalizeDeviceLabel(deviceLabel),
            ClientKind = current!.AccountType == "Staff" ? "StaffWeb" : "Patient",
            CreatedAt = now, LastSeenAt = now, LastInteractiveActivityAt = now,
            // Staff and customer sessions both live as long as the refresh token; idle sign-out uses the
            // clinic setting "Tự đăng xuất khi không thao tác" (docs/specs/SESSION-IDLE-TIMEOUT.vi.md).
            ExpiresAt = refreshExpires
        };
        var (refresh, refreshPlaintext) = CreateRefreshToken(session.AccountId, session.Id, refreshExpires);
        refresh.Id = await db.NextAccountEntryIdAsync(ct);
        session.RefreshTokens.Add(refresh);
        user.Sessions.Add(session);
        db.AccountAudits.Add(new AccountAudit
        {
            ActorId = user.Id, TargetId = user.Id, Action = auditAction, Reason = "Đăng nhập",
            OccurredAt = now, AfterJson = "{\"sessionEstablished\":true,\"sessionId\":\"" + session.Id + "\"}"
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var access = IssueAccessToken(user.Id, session.Id, now, accessExpires);
        return new(access, accessExpires, current!, refreshPlaintext, session.Id);
    }

    public async Task<CurrentUser?> ValidateSessionAsync(int accountId, Guid sessionId, CancellationToken ct, bool interactive = false)
    {
        var now = clock.GetUtcNow();
        var idleMinutes = await staffIdle.MinutesAsync(ct);
        // Fast path: every authenticated request runs this, and a page sends many at once. Read without locking the
        // account row; take the lock and write only when something has to change (idle expiry, an interactive bump,
        // or LastSeenAt older than a minute). Otherwise parallel requests of one user queue on the row lock.
        var snapshot = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, ct);
        var seen = snapshot?.Sessions.SingleOrDefault(x => x.Id == sessionId);
        if (seen == null || seen.RevokedAt != null || seen.ExpiresAt <= now) return null;
        var mustLock = seen.LastInteractiveActivityAt.AddMinutes(idleMinutes) <= now
            || interactive && seen.ClientKind != "StaffWeb" && now - seen.LastInteractiveActivityAt >= TimeSpan.FromSeconds(30);
        async Task<CurrentUser?> FromSnapshot() =>
            !snapshot!.IsActive || await users.IsLockedOutAsync(snapshot) ? null : await CurrentAsync(snapshot, ct);
        if (!mustLock && now - seen.LastSeenAt < TimeSpan.FromMinutes(1)) return await FromSnapshot();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!mustLock)
        {
            // Only LastSeenAt is due: one request refreshes it, the others skip instead of queuing on the row.
            var acquired = await db.Database.SqlQuery<int>(
                $"SELECT \"Id\" AS \"Value\" FROM \"USER_ACCOUNT\" WHERE \"Id\" = {accountId} FOR UPDATE SKIP LOCKED").ToListAsync(ct);
            if (acquired.Count == 0) { await tx.RollbackAsync(ct); return await FromSnapshot(); }
        }
        var user = await db.LockAccountAsync(accountId, ct);
        var session = user?.Sessions.SingleOrDefault(x => x.Id == sessionId);
        if (session == null || session.RevokedAt != null || session.ExpiresAt <= now) return null;
        // Staff web reports activity through /api/auth/session/idle; customer sessions (web portal, mobile)
        // count every interactive request. Background polling (/me, notifications) never extends either.
        if (session.LastInteractiveActivityAt.AddMinutes(idleMinutes) <= now)
        {
            await staffIdle.ExpireAsync(session, now, ct); await tx.CommitAsync(ct); return null;
        }
        if (interactive && session.ClientKind != "StaffWeb" && now - session.LastInteractiveActivityAt >= TimeSpan.FromSeconds(30))
        {
            session.LastInteractiveActivityAt = now;
            session.ActivityVersion++;
        }
        // Requests that queued behind the lock find LastSeenAt already refreshed and write nothing.
        if (now - session.LastSeenAt >= TimeSpan.FromMinutes(1)) session.LastSeenAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (user == null || !user.IsActive || await users.IsLockedOutAsync(user)) return null;
        return await CurrentAsync(user, ct);
    }

    public async Task SignOutAsync(int accountId, Guid sessionId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var user = await db.LockAccountAsync(accountId, ct);
        var session = user?.Sessions.SingleOrDefault(x => x.Id == sessionId && x.RevokedAt == null);
        if (session != null)
        {
            AccountSessions.Revoke(session, now);
            db.AccountAudits.Add(new AccountAudit
            {
                ActorId = accountId, TargetId = accountId, Action = "SignOut", Reason = "Đăng xuất",
                OccurredAt = now, AfterJson = "{\"sessionRevoked\":true,\"sessionId\":\"" + sessionId + "\"}"
            });
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task<RefreshResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken)) throw new BusinessException(401, SystemMessages.Get("MSG06"));
        var incomingHash = HashRefreshToken(request.RefreshToken);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var accountId = await db.Database.SqlQuery<int?>($"""
            SELECT u."Id" AS "Value"
            FROM "USER_ACCOUNT" u
            CROSS JOIN LATERAL jsonb_array_elements(COALESCE(u."AuthData"->'Sessions', '[]'::jsonb)) s
            CROSS JOIN LATERAL jsonb_array_elements(COALESCE(s->'RefreshTokens', '[]'::jsonb)) r
            WHERE r->>'TokenHash' = {incomingHash}
            LIMIT 1
            """).SingleOrDefaultAsync(ct);
        if (!accountId.HasValue)
        {
            // Không tìm thấy — token sai hoặc đã bị xóa. Trả 401, KHÔNG thu hồi chain.
            throw new BusinessException(401, SystemMessages.Get("MSG06"));
        }
        // Tài khoản và session còn hiệu lực?
        var user = await db.LockAccountAsync(accountId.Value, ct);
        var session = user?.Sessions.SingleOrDefault(x => x.RefreshTokens.Any(r => r.TokenHash == incomingHash));
        var existing = session?.RefreshTokens.SingleOrDefault(x => x.TokenHash == incomingHash);
        if (existing == null) throw new BusinessException(401, SystemMessages.Get("MSG06"));
        if (session != null && session.RevokedAt == null
            && session.LastInteractiveActivityAt.AddMinutes(await staffIdle.MinutesAsync(ct)) <= now)
        {
            await staffIdle.ExpireAsync(session, now, ct); await transaction.CommitAsync(ct);
            throw new BusinessException(401, SystemMessages.Get("MSG06"));
        }
        if (session?.RevokedAt != null) throw new BusinessException(401, SystemMessages.Get("MSG06"));
        if (session == null || session.RevokedAt != null || session.ExpiresAt <= now
            || user == null || !user.IsActive || await users.IsLockedOutAsync(user))
        {
            await RevokeChainAsync(existing, "ServerInvalidated", now, ct);
            await transaction.CommitAsync(ct);
            throw new BusinessException(401, SystemMessages.Get("MSG06"));
        }
        // Reuse detection: token ACTIVE → xử lý bình thường. REPLACED/REVOKED → thu hồi chain.
        if (existing.Status == "REPLACED" || existing.Status == "REVOKED")
        {
            await RevokeChainAsync(existing, "ReuseDetected", now, ct);
            await transaction.CommitAsync(ct);
            throw new BusinessException(401, SystemMessages.Get("MSG06"));
        }
        // Rotation: cấp access mới, cấp refresh mới, đánh dấu token cũ REPLACED.
        var accessExpires = now.AddMinutes(settings.Value.AccessTokenMinutes);
        var refreshExpires = now.AddDays(settings.Value.RefreshTokenDays);
        var (newRefresh, newRefreshPlaintext) = CreateRefreshToken(existing.AccountId, existing.SessionId, refreshExpires);
        newRefresh.Id = await db.NextAccountEntryIdAsync(ct);
        session.RefreshTokens.Add(newRefresh);
        existing.Status = "REPLACED";
        existing.ReplacedById = newRefresh.Id;
        session.LastSeenAt = now;
        session.ExpiresAt = refreshExpires;
        db.AccountAudits.Add(new AccountAudit
        {
            ActorId = existing.AccountId, TargetId = existing.AccountId, Action = "Refresh", Reason = "Refresh token rotation",
            OccurredAt = now, AfterJson = "{\"sessionId\":\"" + existing.SessionId + "\"}"
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var access = IssueAccessToken(existing.AccountId, existing.SessionId, now, accessExpires);
        return new(access, accessExpires, newRefreshPlaintext, existing.SessionId);
    }

    private async Task<CurrentUser?> CurrentAsync(ApplicationUser user, CancellationToken ct)
    {
        var roles = (await users.GetRolesAsync(user)).Order(StringComparer.Ordinal).ToArray();
        if (roles.Length == 0) return null;
        if (user.AccountType == "Staff")
        {
            if (roles.Any(x => !AccountRoles.Staff.Contains(x))
                || !await db.Employees.AsNoTracking().AnyAsync(x => x.AccountId == user.Id, ct)) return null;
        }
        else if (user.AccountType != "Public" || roles.Any(x => x != AccountRoles.Guest && x != AccountRoles.Patient)) return null;
        var effective = AccountRoles.Effective(roles);
        var access = user.AccountType == "Staff" ? await settingsAccess.ResolveAsync(user.Id,ct) : null;
        var permissions = access?.Permissions ?? Array.Empty<string>();
        if (user.AccountType == "Staff" && roles.Contains(AccountRoles.ClinicOwner))
            permissions = permissions.Append("settings.general.manage").Distinct().ToArray();
        // UC-36: only a current VERIFIED self link counts; never inferred from a role or contact. Re-read on every request.
        var verifiedLink = user.AccountType == "Public" && await db.PatientAccountLinks.AsNoTracking()
            .AnyAsync(x => x.AccountId == user.Id && x.Status == PatientLinkStatus.Verified, ct);
        // The header shows the access group, because the group and not the static role decides what grant-driven staff may do.
        var groupName = access is { GrantDriven: true }
            ? await (from a in db.Set<DCMS.Domain.Features.SystemSettings.StaffAccessAssignment>().AsNoTracking()
                     join g in db.Set<DCMS.Domain.Features.SystemSettings.AccessGroup>().AsNoTracking() on a.GroupId equals g.Id
                     where a.AccountId == user.Id select g.Name).SingleOrDefaultAsync(ct) : null;
        return new(user.Id, user.UserName!, user.FullName, user.AccountType, roles, effective, permissions, verifiedLink, user.PhoneNumber, user.Email, access?.GrantDriven ?? false, groupName);
    }

    private string IssueAccessToken(int accountId, Guid sessionId, DateTimeOffset now, DateTimeOffset expires)
    {
        var jwt = new JwtSecurityToken(settings.Value.Issuer, settings.Value.Audience,
            [new Claim(JwtRegisteredClaimNames.Sub, accountId.ToString()), new Claim("sid", sessionId.ToString()),
             new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())],
            notBefore: now.UtcDateTime, expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Value.SigningKey)),
                SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    /// <summary>
    /// Tạo refresh token mới: 32 byte random từ CSPRNG, base64url encoding.
    /// Lưu SHA-256 hash hex vào DB. Plaintext trả về client MỘT LẦN.
    /// </summary>
    private static (AuthRefreshToken Entity, string Plaintext) CreateRefreshToken(
        int accountId, Guid sessionId, DateTimeOffset expires)
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        var plaintext = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var entity = new AuthRefreshToken
        {
            AccountId = accountId, SessionId = sessionId,
            TokenHash = HashRefreshToken(plaintext),
            IssuedAt = DateTimeOffset.UtcNow, ExpiresAt = expires, Status = "ACTIVE"
        };
        return (entity, plaintext);
    }

    private static string HashRefreshToken(string plaintext)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(plaintext), hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task RevokeChainAsync(AuthRefreshToken existing, string reason, DateTimeOffset now, CancellationToken ct)
    {
        // Thu hồi toàn bộ session cùng account (nếu chain reuse) — phòng token bị đánh cắp.
        var owner = await db.Users.SingleAsync(x => x.Id == existing.AccountId, ct);
        AccountSessions.Revoke(owner, now);
        db.AccountAudits.Add(new AccountAudit
        {
            ActorId = existing.AccountId, TargetId = existing.AccountId,
            Action = "RefreshReuse", Reason = reason, OccurredAt = now,
            AfterJson = "{\"reuseDetected\":true,\"sessionId\":\"" + existing.SessionId + "\"}"
        });
        await db.SaveChangesAsync(ct);
    }

    private static string NormalizeDeviceLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Unknown device";
        var trimmed = raw.Trim();
        return trimmed.Length <= 120 ? trimmed : trimmed[..120];
    }

    private static void DenySignIn() => throw new BusinessException(401, SystemMessages.Get("MSG07"));
}
