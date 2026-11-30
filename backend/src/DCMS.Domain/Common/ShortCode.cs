using System.Security.Cryptography;

namespace DCMS.Domain.Common;

/// <summary>
/// Mã ngắn dễ đọc cho chứng từ nghiệp vụ: PREFIX-yyMMdd-XXXX (vd. LH-261130-K7Q2).
/// Bảng chữ bỏ các ký tự dễ nhầm (0/O, 1/I/L). Ngày theo giờ phòng khám (UTC+7).
/// Người gọi phải kiểm tra trùng rồi sinh lại (xem <see cref="NewUniqueAsync"/>).
/// </summary>
public static class ShortCode
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private static readonly TimeSpan ClinicOffset = TimeSpan.FromHours(7);

    public static string New(string prefix, DateTimeOffset now, int length = 4) =>
        $"{prefix}-{now.ToOffset(ClinicOffset):yyMMdd}-{RandomNumberGenerator.GetString(Alphabet, length)}";

    /// <summary>Sinh mã chưa tồn tại; sau vài lần trùng thì tăng độ dài phần ngẫu nhiên.</summary>
    public static async Task<string> NewUniqueAsync(string prefix, DateTimeOffset now,
        Func<string, CancellationToken, Task<bool>> exists, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var code = New(prefix, now, attempt < 5 ? 4 : 6);
            if (!await exists(code, ct)) return code;
        }
    }
}
