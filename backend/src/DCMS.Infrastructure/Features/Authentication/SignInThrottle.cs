using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace DCMS.Infrastructure.Features.Authentication;

/// Sign-in brute-force limit per identifier (docs/specs/SIGN-IN-THROTTLE.md).
public sealed class SignInThrottleSettings
{
    public int MaxFailures { get; set; } = 5;
    public int WindowMinutes { get; set; } = 15;
    public bool IsValid() => MaxFailures is >= 1 and <= 1000 && WindowMinutes is >= 1 and <= 1440;
}

public sealed class SignInThrottle(IOptions<SignInThrottleSettings> options, TimeProvider clock)
{
    private const int MaxTrackedIdentifiers = 50_000;
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> failures = new(StringComparer.Ordinal);

    private TimeSpan Window => TimeSpan.FromMinutes(options.Value.WindowMinutes);

    private static string Key(string identifier) => identifier.Trim().ToUpperInvariant();

    public bool IsBlocked(string identifier)
    {
        if (!failures.TryGetValue(Key(identifier), out var hits)) return false;
        var now = clock.GetUtcNow();
        lock (hits)
        {
            hits.RemoveAll(x => now - x >= Window);
            return hits.Count >= options.Value.MaxFailures;
        }
    }

    public void RecordFailure(string identifier)
    {
        var now = clock.GetUtcNow();
        if (failures.Count >= MaxTrackedIdentifiers) Prune(now);
        var hits = failures.GetOrAdd(Key(identifier), _ => []);
        lock (hits)
        {
            hits.RemoveAll(x => now - x >= Window);
            hits.Add(now);
        }
    }

    public void Reset(string identifier) => failures.TryRemove(Key(identifier), out _);

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, hits) in failures)
        {
            lock (hits)
            {
                hits.RemoveAll(x => now - x >= Window);
                if (hits.Count == 0) failures.TryRemove(key, out _);
            }
        }
    }
}
