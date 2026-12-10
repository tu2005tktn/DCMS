using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DCMS.Infrastructure.Common;

/// <summary>
/// SHA-256 fingerprint of an idempotent command, stored in the feature's *Receipt row
/// and compared on retry (a different fingerprint for the same RequestKey is rejected).
/// Stored fingerprints must stay stable: a service must keep passing the same
/// <see cref="JsonSerializerOptions"/> it has always used.
/// </summary>
internal static class RequestFingerprint
{
    /// <summary>Hex SHA-256 of the UTF-8 bytes of <paramref name="value"/>.</summary>
    public static string OfText(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Hex SHA-256 of <paramref name="payload"/> serialized as JSON with <paramref name="options"/>.</summary>
    public static string OfJson(object payload, JsonSerializerOptions? options = null) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, options)));
}
