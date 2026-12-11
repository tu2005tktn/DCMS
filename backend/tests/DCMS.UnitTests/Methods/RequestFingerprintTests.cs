using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCMS.Infrastructure.Common;
using Xunit;

namespace DCMS.UnitTests.Methods;

/// <summary>
/// RequestFingerprint replaced per-service Hash() copies. Fingerprints already stored in *Receipt rows
/// must still match, so each helper must equal the formula the services used before.
/// </summary>
public sealed class RequestFingerprintTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly object Payload = new { BranchId = 3, Note = "Hẹn tái khám", At = new DateOnly(2026, 12, 10), Items = new[] { 1, 2 } };

    [Fact]
    public void OfText_matches_legacy_string_hash() =>
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("abc|Lịch hẹn"))),
            RequestFingerprint.OfText("abc|Lịch hẹn"));

    [Fact]
    public void OfJson_with_options_matches_legacy_serialize_then_utf8_hash() =>
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Payload, Web)))),
            RequestFingerprint.OfJson(Payload, Web));

    [Fact]
    public void OfJson_with_options_matches_legacy_utf8_bytes_hash() =>
        Assert.Equal(Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Payload, Web))),
            RequestFingerprint.OfJson(Payload, Web));

    [Fact]
    public void OfJson_without_options_matches_legacy_default_serializer_hash() =>
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Payload)))),
            RequestFingerprint.OfJson(Payload));
}
