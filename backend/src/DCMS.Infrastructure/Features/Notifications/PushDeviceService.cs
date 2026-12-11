using DCMS.Application.Common;
using DCMS.Application.Features.Notifications;
using DCMS.Domain.Features.Appointments;
using DCMS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DCMS.Infrastructure.Features.Notifications;

// Push tokens registered by the mobile app (only Android is supported). A token belongs to one account at a time.
public sealed class PushDeviceService(DcmsDbContext db) : IPushDeviceService
{
    public async Task RegisterAsync(int accountId, string? token, string? platform, CancellationToken ct)
    {
        if (platform != "android" || string.IsNullOrWhiteSpace(token)
            || token.Length > 512 || token.Any(char.IsWhiteSpace))
            throw new BusinessException(400, SystemMessages.Get("MSG07"));
        var device = await db.PushDevices.SingleOrDefaultAsync(x => x.Token == token, ct);
        if (device is null)
            db.PushDevices.Add(new PushDevice { AccountId = accountId, Token = token,
                Platform = "android", UpdatedAt = DateTimeOffset.UtcNow });
        else
        {
            device.AccountId = accountId;
            device.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }

    // Only removes the caller's own registration of the token.
    public async Task RemoveAsync(int accountId, string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new BusinessException(400, SystemMessages.Get("MSG07"));
        await db.PushDevices.Where(x => x.AccountId == accountId && x.Token == token).ExecuteDeleteAsync(ct);
    }
}
