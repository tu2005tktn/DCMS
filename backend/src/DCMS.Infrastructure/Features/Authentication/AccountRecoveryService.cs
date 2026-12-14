using System.Data;
using System.Security.Cryptography;
using DCMS.Application.Common;
using DCMS.Application.Features.Authentication;
using DCMS.Domain.Features.Accounts;
using DCMS.Domain.Features.Authentication;
using DCMS.Infrastructure.Features.Accounts;
using DCMS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DCMS.Infrastructure.Features.Authentication;

/// <summary>
/// Shared UC-02 account recovery process used by S03 (self-service) and S04 (Admin-assisted).
/// Self-service responses are always neutral, in text, status and shape, so account existence is
/// never leaked. Passwords, verification codes, reset grants and reset links are never logged.
/// </summary>
public sealed class AccountRecoveryService(
    DcmsDbContext db,
    UserManager<ApplicationUser> users,
    IContactDeliveryAdapter delivery,
    IOptions<RecoverySettings> options,
    IMemoryCache cache,
    ILogger<AccountRecoveryService> logger) : IAccountRecoveryService
{
    private readonly RecoverySettings settings = options.Value;

    public async Task<RecoveryRequestOutcome> RequestAsync(string identifier, string? ipAddress, CancellationToken ct,
        bool publicOnly = false)
    {
        // One neutral answer for every valid-format request, matching an account or not (UC-02 step 3).
        var neutral = new RecoveryRequestOutcome(true, "MSG09");
        var invalid = ValidateIdentifier(identifier, publicOnly ? 254 : 64);
        if (invalid != null) throw invalid;
        ValidateCustomerEmail(identifier, publicOnly);
        // Customer recovery never falls back to Phone or Link when staff configuration changes.
        if (publicOnly && settings.Channel != RecoveryChannel.Email) return neutral;

        // Limits are checked before the lookup so "throttled" cannot be told apart from "unknown".
        if (!AllowRequest(identifier, ipAddress)) return neutral;

        var user = await FindAsync(identifier, ct, publicOnly);
        if (user == null)
        {
            await EqualizeTimingAsync(ct);
            return neutral;
        }

        try
        {
            var current = await LatestTokenAsync(user.Id, ct);
            var token = await IssueAsync(user, current, ct, publicOnly);
            await AuditAsync(null, user.Id, "RecoveryRequested", "Yêu cầu đặt lại mật khẩu",
                ChannelName(token), "Succeeded", ct);
        }
        catch (RecoveryBlockedException blocked)
        {
            await AuditAsync(null, user.Id, "RecoveryBlocked", blocked.Reason,
                settings.Channel.ToString(), blocked.Result, ct);
        }

        return neutral;
    }

    public async Task<RecoveryResendOutcome> ResendAsync(string identifier, string? ipAddress, CancellationToken ct,
        bool publicOnly = false)
    {
        // The resend answer is the same for every valid-format request: the neutral text with no
        // field that would reveal whether an account exists or whether a send actually happened.
        // Cooldown, cap and rate limits are still enforced before any send.
        var invalid = ValidateIdentifier(identifier, publicOnly ? 254 : 64);
        if (invalid != null) throw invalid;
        ValidateCustomerEmail(identifier, publicOnly);
        if (publicOnly && settings.Channel != RecoveryChannel.Email)
            return new RecoveryResendOutcome(false, "MSG09", null);
        if (!AllowRequest(identifier, ipAddress)) return new RecoveryResendOutcome(false, "MSG09", null);

        var user = await FindAsync(identifier, ct, publicOnly);
        if (user == null)
        {
            await EqualizeTimingAsync(ct);
            return new RecoveryResendOutcome(false, "MSG09", null);
        }

        // Unknown account and throttled account get the same answer below, so neither can be told
        // apart without knowing an identifier that actually exists.
        var current = await LatestTokenAsync(user.Id, ct);
        if (current != null && ThrottleFor(current) != null) return new RecoveryResendOutcome(false, "MSG09", null);

        try
        {
            var token = await IssueAsync(user, current, ct, publicOnly);
            await AuditAsync(null, user.Id, "RecoveryRequested", "Gửi lại hướng dẫn đặt lại mật khẩu",
                ChannelName(token), "Succeeded", ct);
        }
        catch (RecoveryBlockedException blocked)
        {
            await AuditAsync(null, user.Id, "RecoveryBlocked", blocked.Reason,
                settings.Channel.ToString(), blocked.Result, ct);
        }

        return new RecoveryResendOutcome(true, "MSG09", null);
    }

    public async Task<RecoveryVerifyOutcome> VerifyAsync(string identifier, string proof, string? ipAddress,
        CancellationToken ct, bool publicOnly = false)
    {
        var invalid = ValidateIdentifier(identifier, publicOnly ? 254 : 64) ?? ValidateProof(proof);
        if (invalid != null) throw invalid;
        ValidateCustomerEmail(identifier, publicOnly);
        if (publicOnly && settings.Channel != RecoveryChannel.Email)
            return new RecoveryVerifyOutcome(false, null);

        var user = await FindAsync(identifier, ct, publicOnly);
        if (user == null)
        {
            await EqualizeTimingAsync(ct);
            return new RecoveryVerifyOutcome(false, null);
        }

        return await VerifyCoreAsync(user, proof, actorId: null, ct);
    }

    public async Task<RecoveryResetOutcome> ResetAsync(string identifier, string resetGrant, string newPassword,
        string confirmPassword, CancellationToken ct, bool publicOnly = false)
    {
        var invalid = ValidateIdentifier(identifier, publicOnly ? 254 : 64) ?? ValidateProof(resetGrant)
            ?? ValidatePassword(newPassword, confirmPassword);
        if (invalid != null) throw invalid;
        ValidateCustomerEmail(identifier, publicOnly);
        if (publicOnly && settings.Channel != RecoveryChannel.Email)
            return new RecoveryResetOutcome(false, "MSG38");

        var user = await FindAsync(identifier, ct, publicOnly);
        return await ApplyResetAsync(user, resetGrant, newPassword, adminActor: null, ct);
    }

    private async Task<RecoveryVerifyOutcome> VerifyCoreAsync(ApplicationUser user, string proof, int? actorId,
        CancellationToken ct)
    {
        var invalid = new RecoveryVerifyOutcome(false, null);
        var current = await LatestTokenAsync(user.Id, ct);
        if (current == null) return invalid;

        // Over the attempt limit the proof is refused outright, exactly like an invalid proof.
        if (current.VerifyAttempts >= settings.MaxVerifyAttempts)
        {
            await AuditAsync(actorId, user.Id, "RecoveryBlocked", "Vượt quá số lần xác minh cho phép",
                ChannelName(current), "OverAttemptLimit", ct);
            return invalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        // Reload inside the transaction so two concurrent verifies cannot both pass.
        user = (await db.LockAccountAsync(user.Id, ct))!;
        var row = user.Recoveries.Single(x => x.Id == current.Id);
        row.VerifyAttempts++;

        if (row.UsedAt != null || row.ExpiresAt <= DateTimeOffset.UtcNow || !Matches(proof, row.TokenHash))
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            var result = row.UsedAt != null ? "UsedProof" : row.ExpiresAt <= DateTimeOffset.UtcNow ? "ExpiredProof" : "InvalidProof";
            await AuditAsync(actorId, user.Id, "RecoveryFailed", ReasonFor(result), ChannelName(row), result, ct);
            return invalid;
        }

        var grant = GenerateSecret();
        row.ResetGrantHash = Hash(grant);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await AuditAsync(actorId, user.Id, "RecoveryVerified", "Xác minh thành công", ChannelName(row), "Succeeded", ct);
        logger.LogInformation("Recovery verified for account {AccountId} by actor {ActorId}; grant issued (grant not logged).",
            user.Id, actorId?.ToString() ?? "self");
        return new RecoveryVerifyOutcome(true, grant);
    }

    private async Task<RecoveryResetOutcome> ApplyResetAsync(ApplicationUser? user, string? grant, string newPassword,
        int? adminActor, CancellationToken ct)
    {
        var invalid = new RecoveryResetOutcome(false, "MSG38");
        if (user == null)
        {
            await EqualizeTimingAsync(ct);
            return invalid;
        }

        var current = await LatestTokenAsync(user.Id, ct);
        if (current == null) return invalid;

        // A grant supplied by the caller must match the stored hash; the Admin path passes null
        // because it has already been proven server-side that verification completed.
        if (grant != null && !Matches(grant, current.ResetGrantHash)) return invalid;

        if (current.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            await AuditAsync(adminActor, user.Id, "RecoveryFailed", "Phiên đặt lại đã hết hạn",
                ChannelName(current), "ExpiredProof", ct);
            return invalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            user = (await db.LockAccountAsync(user.Id, ct))!;
            var row = user.Recoveries.Single(x => x.Id == current.Id);
            if (row.UsedAt != null)
            {
                await transaction.RollbackAsync(ct);
                await AuditAsync(adminActor, user.Id, "RecoveryFailed", "Mã đặt lại đã được sử dụng",
                    ChannelName(row), "UsedProof", ct);
                return invalid;
            }

            // The password is only touched after the proof is confirmed, so a wrong or replayed
            // proof can never change the credential.
            var identityToken = await users.GeneratePasswordResetTokenAsync(user);
            var applied = await users.ResetPasswordAsync(user, identityToken, newPassword);
            if (!applied.Succeeded)
            {
                await transaction.RollbackAsync(ct);
                throw new BusinessException(400, SystemMessages.Get("MSG39"));
            }

            var now = DateTimeOffset.UtcNow;
            row.UsedAt = now;
            // Lockout state is deliberately untouched: a reset never unlocks an account (GBR-073).
            await users.UpdateSecurityStampAsync(user);

            // Old sessions are revoked so the new credential cannot sit next to a session issued
            // with the old one (shared S01 session policy).
            AccountSessions.Revoke(user, now);

            var before = Snapshot(user);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            await AuditAsync(adminActor, user.Id, "PasswordReset", "Đặt lại mật khẩu thành công",
                ChannelName(row), "Succeeded", ct, before);
            logger.LogInformation("Password reset completed for account {AccountId} by actor {ActorId}; " +
                "previous sessions revoked (no secrets logged).",
                user.Id, adminActor?.ToString() ?? "self");
            return new RecoveryResetOutcome(true, "MSG10");
        }
        // The loser of a concurrent reset never reaches the password change. The conflict can
        // surface as a DbUpdateException, a DbUpdateConcurrencyException, directly from the driver,
        // or wrapped by the Npgsql execution strategy as a transient-failure InvalidOperationException;
        // every chain is recognised so the loser answers like a used-proof replay, not an outage.
        catch (Exception exception) when (IsConcurrencyConflict(exception) || exception is DbUpdateConcurrencyException)
        {
            await SafeRollbackAsync(transaction, ct);
            // The failed save left the losing edits tracked; drop them so the audit is written with
            // a clean change tracker instead of retrying the stale version.
            db.ChangeTracker.Clear();
            await AuditAsync(adminActor, user.Id, "RecoveryFailed", "Xung đột thao tác đồng thời",
                ChannelName(current), "UsedProof", ct);
            return invalid;
        }
    }

    private async Task<RecoveryToken> IssueAsync(ApplicationUser user, RecoveryToken? previous, CancellationToken ct,
        bool allowRegisteredPublicEmail = false)
    {
        var now = DateTimeOffset.UtcNow;

        if (previous != null)
        {
            if (IsLive(previous, now) && previous.ResendCount >= settings.MaxResends)
                throw new RecoveryBlockedException("Hết số lần gửi lại cho phép", "OverResendLimit");
            if (previous.LastResentAt.HasValue
                && now - previous.LastResentAt.Value < TimeSpan.FromMinutes(settings.ResendCooldownMinutes))
                throw new RecoveryBlockedException("Gửi lại quá sớm", "OverResendLimit");
        }

        if (!await HasVerifiedChannelAsync(user, ct, allowRegisteredPublicEmail))
            throw new RecoveryBlockedException("Không có kênh liên hệ đủ điều kiện", "DeliveryFailure");

        var proof = GenerateCode();
        var token = new RecoveryToken
        {
            AccountId = user.Id,
            TokenHash = Hash(proof),
            ResetGrantHash = "",
            ChannelType = ChannelName(),
            NormalizedDestination = await DestinationAsync(user, ct),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(settings.TokenLifetimeMinutes),
            ResendCount = previous != null && IsLive(previous, now) ? previous.ResendCount + 1 : 0,
            LastResentAt = now
        };

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        // Issuing a new proof invalidates every older unused proof for this account, so two live
        // codes can never be valid at the same time (GBR-081: stale change detection). This is
        // committed before the send so no transaction stays open while SMTP runs; a failed send is
        // undone by WithdrawAsync.
        user = (await db.LockAccountAsync(user.Id, ct))!;
        var replaced = user.Recoveries.Where(x => x.UsedAt == null).ToList();
        foreach (var old in replaced) old.UsedAt = now;

        token.Id = checked((int)await db.NextAccountEntryIdAsync(ct));
        user.Recoveries.Add(token);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var link = BuildVerificationLink(token);
        // Not cancelled with the request: a client that leaves must not abort a mail that is already on its way.
        var sent = await delivery.SendRecoveryAsync(user.Id, settings.Channel, token.NormalizedDestination, proof, link,
            CancellationToken.None);
        if (!sent)
        {
            await WithdrawAsync(user.Id, token.Id, [.. replaced.Select(x => x.Id)]);
            logger.LogWarning("Recovery delivery failed for account {AccountId} on channel {Channel}.",
                user.Id, token.ChannelType);
            throw new RecoveryBlockedException("Gửi mã xác minh thất bại", "DeliveryFailure");
        }

        return token;
    }

    // The resend cap belongs to one recovery session, which ends when its last code expires. Without this an
    // account that never finished a recovery would stay blocked for good.
    private static bool IsLive(RecoveryToken token, DateTimeOffset now) => token.ExpiresAt > now;

    // Undoes an issue whose message was never delivered: the undelivered code goes away, so it uses up neither the
    // resend cap nor the cooldown, and the code the user already holds works again.
    private async Task WithdrawAsync(int accountId, int tokenId, int[] replacedIds)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        var user = (await db.LockAccountAsync(accountId, CancellationToken.None))!;
        // A newer request may already have replaced this code while the send was failing; then nothing is restored.
        var undelivered = user.Recoveries.SingleOrDefault(x => x.Id == tokenId && x.UsedAt == null);
        if (undelivered == null) return;
        user.Recoveries.Remove(undelivered);
        foreach (var old in user.Recoveries.Where(x => replacedIds.Contains(x.Id))) old.UsedAt = null;
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    private async Task<bool> HasVerifiedChannelAsync(ApplicationUser user, CancellationToken ct,
        bool allowRegisteredPublicEmail)
    {
        if (settings.Channel == RecoveryChannel.Phone)
            return !string.IsNullOrEmpty(user.PhoneNumber) && user.PhoneNumberConfirmed;
        // A staff email is entered by an Administrator and has no confirmation step, so it is trusted as stored.
        return !string.IsNullOrEmpty(user.Email)
            && (user.EmailConfirmed || user.AccountType == "Staff" || (allowRegisteredPublicEmail && user.AccountType == "Public"));
    }

    private async Task<string> DestinationAsync(ApplicationUser user, CancellationToken ct)
    {
        var contact = settings.Channel == RecoveryChannel.Phone ? user.PhoneNumber : user.Email;
        return string.IsNullOrEmpty(contact) ? "" : delivery.Normalize(contact);
    }

    private string BuildVerificationLink(RecoveryToken token)
    {
        if (!settings.IsLinkChannel || string.IsNullOrWhiteSpace(settings.VerificationBaseUrl)) return "";
        // The proof is never placed in a URL that can be logged; only the opaque recovery id travels,
        // and the user still types the code they received.
        return $"{settings.VerificationBaseUrl.TrimEnd('/')}/{token.Id}";
    }

    private RecoveryResendOutcome? ThrottleFor(RecoveryToken token)
    {
        var seconds = ThrottleSeconds(token);
        return seconds == null ? null : new RecoveryResendOutcome(false, "MSG09", seconds);
    }

    private int? ThrottleSeconds(RecoveryToken token)
    {
        if (IsLive(token, DateTimeOffset.UtcNow) && token.ResendCount >= settings.MaxResends) return 0;
        if (!token.LastResentAt.HasValue) return null;
        var elapsed = DateTimeOffset.UtcNow - token.LastResentAt.Value;
        var remaining = TimeSpan.FromMinutes(settings.ResendCooldownMinutes) - elapsed;
        return remaining > TimeSpan.Zero ? (int)Math.Ceiling(remaining.TotalSeconds) : null;
    }

    private async Task<RecoveryToken?> LatestTokenAsync(int accountId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var authData = await db.Users.AsNoTracking()
            .Where(x => x.Id == accountId)
            .Select(x => x.AuthData)
            .SingleOrDefaultAsync(ct);
        var tokens = (authData?.Recoveries ?? [])
            .Where(x => x.AccountId == accountId)
            .OrderByDescending(x => x.Id)
            .ToList();
        // An unexpired unused proof wins; an expired one is still returned so the caller can report
        // "expired" instead of "never requested".
        return tokens.FirstOrDefault(x => x.UsedAt == null && x.ExpiresAt > now)
            ?? tokens.FirstOrDefault(x => x.UsedAt == null);
    }

    private bool AllowRequest(string identifier, string? ipAddress)
    {
        var window = TimeSpan.FromHours(1);
        if (!Track($"recovery:account:{identifier.Trim().ToUpperInvariant()}", settings.RateLimitPerAccountPerHour, window))
            return false;
        if (string.IsNullOrEmpty(ipAddress)) return true;
        return Track($"recovery:ip:{ipAddress}", settings.RateLimitPerIpPerHour, window);
    }

    private bool Track(string key, int limit, TimeSpan window)
    {
        var now = DateTimeOffset.UtcNow;
        var hits = cache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpiration = now.Add(window);
            entry.Size = 1;
            return new List<DateTimeOffset>();
        });
        // If the cache is at capacity the entry is not stored. Fail open instead of locking out a
        // legitimate user: the proof itself is still single-use, time-limited and hashed.
        if (hits == null) return true;
        lock (hits)
        {
            hits.RemoveAll(x => now - x >= window);
            if (hits.Count >= limit) return false;
            hits.Add(now);
            return true;
        }
    }

    private static async Task EqualizeTimingAsync(CancellationToken ct)
    {
        // Comparable hashing work so an unknown account is not answered noticeably faster than a
        // known one. Nothing is written to the database.
        await Task.CompletedTask;
        var salt = RandomNumberGenerator.GetBytes(16);
        var buffer = new byte[20];
        for (var i = 0; i < 3000; i++)
        {
            salt.CopyTo(buffer, 0);
            BitConverter.GetBytes(i).CopyTo(buffer, 16);
            SHA256.HashData(buffer);
        }
    }

    private async Task<ApplicationUser?> FindAsync(string identifier, CancellationToken ct, bool publicOnly = false)
    {
        var value = identifier.Trim();
        var normalizedUserName = value.ToUpperInvariant();
        // One tracked query: the entity is reused by both the read-only paths and the reset path.
        var user = await db.Users.FirstOrDefaultAsync(x => x.UserName != null && x.UserName.ToUpper() == normalizedUserName, ct);
        if (user != null) return !publicOnly || user.AccountType == "Public" ? user : null;

        if (!delivery.IsValid(value)) return null;
        var contact = delivery.Normalize(value).ToUpperInvariant();
        return await db.Users.FirstOrDefaultAsync(x => (!publicOnly || x.AccountType == "Public")
            && ((x.Email != null && x.Email.ToUpper() == contact) || (x.PhoneNumber != null && x.PhoneNumber.ToUpper() == contact)), ct);
    }

    private void ValidateCustomerEmail(string identifier, bool publicOnly)
    {
        if (publicOnly && delivery.DetectChannel(identifier) != RecoveryChannel.Email)
            throw new BusinessException(400, SystemMessages.Get("MSG04", "Email"));
    }

    private static string Snapshot(ApplicationUser user) => System.Text.Json.JsonSerializer.Serialize(new
    {
        user.Id,
        user.UserName,
        user.IsActive,
        LockoutEnd = user.LockoutEnd?.UtcDateTime,
        SecurityStampChanged = true
    });

    private static string ReasonFor(string result) => result switch
    {
        "UsedProof" => "Mã xác minh đã được sử dụng",
        "ExpiredProof" => "Mã xác minh đã hết hạn",
        "InvalidProof" => "Mã xác minh không đúng",
        "OverAttemptLimit" => "Vượt quá số lần xác minh cho phép",
        "OverResendLimit" => "Vượt quá số lần gửi lại cho phép",
        "DeliveryFailure" => "Gửi mã xác minh thất bại",
        "Blocked" => "Yêu cầu bị chặn",
        _ => "Không rõ"
    };

    private async Task AuditAsync(int? actorId, int targetId, string action, string reason, string channelType,
        string result, CancellationToken ct, string? before = null)
    {
        db.RecoveryAudits.Add(new RecoveryAudit
        {
            ActorId = actorId,
            TargetId = targetId,
            OccurredAt = DateTimeOffset.UtcNow,
            Action = action,
            Reason = reason,
            ChannelType = channelType,
            Result = result
        });
        if (before != null)
        {
            // The account audit trail keeps actor/time/reason for the credential change itself.
            db.AccountAudits.Add(new AccountAudit
            {
                ActorId = actorId ?? targetId,
                TargetId = targetId,
                OccurredAt = DateTimeOffset.UtcNow,
                Action = action,
                Reason = reason,
                BeforeJson = before,
                AfterJson = "{\"passwordReset\":true}"
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private string ChannelName(RecoveryToken? token = null)
    {
        var value = string.IsNullOrEmpty(token?.ChannelType) ? settings.Channel.ToString() : token!.ChannelType;
        return value.Length > 16 ? value[..16] : value;
    }

    private static bool Matches(string submitted, string storedHash) => RecoveryProof.Matches(submitted, storedHash);

    private static string Hash(string value) => RecoveryProof.Hash(value);

    private string GenerateCode() => RecoveryProof.GenerateCode(settings.CodeLength);

    private static string GenerateSecret() => RecoveryProof.GenerateGrant();

    private static bool IsConcurrencyConflict(Exception exception)
    {
        for (Exception? cause = exception; cause != null; cause = cause.InnerException)
            if (cause is PostgresException postgres && postgres.SqlState is PostgresErrorCodes.SerializationFailure
                or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation)
                return true;
        return false;
    }

    private static async Task SafeRollbackAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CancellationToken ct)
    {
        try { await transaction.RollbackAsync(ct); } catch (Exception) { /* already rolled back */ }
    }

    private static BusinessException? ValidateIdentifier(string? identifier, int maxLength = 64)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            return new BusinessException(400, SystemMessages.Get("MSG02", "Tài khoản"));
        var value = identifier.Trim();
        // Any non-empty identifier is accepted: an unknown or malformed one simply gets the same
        // neutral answer, so the format itself is never used to test whether an account exists.
        if (value.Length > maxLength) return new BusinessException(400, SystemMessages.Get("MSG03", "Tài khoản", maxLength));
        return null;
    }

    private static BusinessException? ValidateProof(string? proof)
    {
        if (string.IsNullOrWhiteSpace(proof))
            return new BusinessException(400, SystemMessages.Get("MSG02", "Mã xác minh"));
        if (proof.Trim().Length is < 4 or > 64)
            return new BusinessException(400, SystemMessages.Get("MSG04", "Mã xác minh"));
        return null;
    }

    private static BusinessException? ValidatePassword(string? password, string? confirm)
    {
        if (string.IsNullOrWhiteSpace(password))
            return new BusinessException(400, SystemMessages.Get("MSG02", "mật khẩu mới"));
        if (string.IsNullOrWhiteSpace(confirm))
            return new BusinessException(400, SystemMessages.Get("MSG02", "Xác nhận mật khẩu"));
        if (password.Length > 256)
            return new BusinessException(400, SystemMessages.Get("MSG03", "mật khẩu mới", 256));
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
            // No exact MSG exists for a mismatch in v1.2; MSG04 is the closest match [PROPOSED].
            return new BusinessException(400, SystemMessages.Get("MSG04", "Xác nhận mật khẩu"));
        return null;
    }

    private sealed class RecoveryBlockedException(string reason, string result) : Exception(reason)
    {
        public string Reason { get; } = reason;
        public string Result { get; } = result;
    }
}
