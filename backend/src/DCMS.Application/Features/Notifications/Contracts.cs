using DCMS.Application.Common;

namespace DCMS.Application.Features.Notifications;

// ============================================================================
// S26 — Notification contracts (TV5 server side)
// ============================================================================

/// <summary>Loại notification — khớp với mobile DTO. KHÔNG chứa chẩn đoán (GBR-081).</summary>
public enum NotificationKind
{
    AppointmentBooked,
    AppointmentRescheduled,
    AppointmentCancelled,
    ReminderUpcoming,
    SupportRequestUpdate,
    NoShow,
    ScheduleReduced,
    FollowUpBookingRequested,
    MedicalRecordUpdated,
    PrescriptionReady,
    TreatmentUpdated,
    PaymentRecorded,
}

/// <summary>Kênh dispatch — InApp authoritative, external qua adapter.</summary>
public enum NotificationChannel
{
    InApp,
    Email,
    Push,
    Sms,
}

/// <summary>Trạng thái dispatch.</summary>
public enum DispatchStatus
{
    Pending,
    Sent,
    Delivered,
    Failed,
    Retrying,
}

/// <summary>Một lần gửi qua một kênh (tracking retry).</summary>
public sealed record NotificationAttempt(
    NotificationChannel Channel,
    DispatchStatus Status,
    int AttemptCount,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? NextRetryAt,
    string? ErrorMessage);

/// <summary>Notification DTO trả cho client.</summary>
public sealed record NotificationDto(
    string Id,
    int? AccountId,
    NotificationKind Kind,
    string Title,
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt,
    string? AppointmentId,
    string? RequestId,
    string? DeepLink,
    IReadOnlyList<NotificationAttempt> Attempts,
    bool HasExternalFailure,
    string DedupeKey);

/// <summary>Query string cho GET /api/notifications.</summary>
public sealed record ListNotificationsQuery(bool? UnreadOnly, int? Limit, string? Cursor);

/// <summary>Kết quả list (cursor-based pagination).</summary>
public sealed record ListNotificationsResult(IReadOnlyList<NotificationDto> Items, string? NextCursor);

/// <summary>Body cho mark-read (1 hoặc nhiều id).</summary>
public sealed record MarkReadRequest(IReadOnlyList<string> NotificationIds, int ExpectedAccountId);

/// <summary>Kết quả mark-read (id nào thành công, id nào skip vì lỗi quyền/timeout).</summary>
public sealed record MarkReadResult(IReadOnlyList<string> Marked, IReadOnlyList<string> Skipped);

/// <summary>Body cho check-deep-link (server re-check quyền).</summary>
public sealed record CheckDeepLinkRequest(string DeepLink);

/// <summary>Kết quả check-deep-link.</summary>
public sealed record CheckDeepLinkResult(bool Allowed, string? Reason);

/// <summary>Body cho test ping (chỉ Development env).</summary>
public sealed record TestRealtimePingRequest(
    int? AccountId,
    int? BranchId,
    NotificationKind Kind,
    string Title,
    string Body,
    string? DeepLink,
    string? DedupeKey);

/// <summary>
/// Port service. UI gọi qua INotificationService; storage do infra triển khai INotificationStore.
/// In-memory store đầu tiên (S26+ phase 2), sau này thay bằng EF Core giữ nguyên interface.
/// </summary>
public interface INotificationService
{
    /// <summary>Lấy notification của account hiện tại, có phân trang.</summary>
    Task<ListNotificationsResult> ListAsync(int accountId, ListNotificationsQuery query, CancellationToken ct);

    /// <summary>Mark 1 hoặc nhiều notification là đã đọc; trả danh sách id đã mark / skip.</summary>
    Task<MarkReadResult> MarkReadAsync(int accountId, MarkReadRequest request, CancellationToken ct);

    /// <summary>Mark 1 notification (tiện cho tap-to-read).</summary>
    Task<MarkReadResult> MarkReadOneAsync(string id, int expectedAccountId, CancellationToken ct);

    /// <summary>Đếm unread (cho badge).</summary>
    Task<int> CountUnreadAsync(int accountId, CancellationToken ct);

    /// <summary>Server re-check quyền trước khi mở deep link (S26).</summary>
    Task<CheckDeepLinkResult> CheckDeepLinkAsync(int accountId, string deepLink, CancellationToken ct);

    /// <summary>Tạo + dispatch notification (gọi từ booking handler hoặc test ping).</summary>
    /// <returns>DTO đã tạo (idempotent theo dedupeKey).</returns>
    Task<NotificationDto> CreateAsync(
        int? accountId,
        int? branchId,
        NotificationKind kind,
        string title,
        string body,
        string? appointmentId,
        string? requestId,
        string? deepLink,
        IReadOnlyList<NotificationChannel>? channels,
        string dedupeKey,
        CancellationToken ct);
}

/// <summary>Abstraction cho storage — dễ thay bằng EF Core ở phase tiếp theo.</summary>
public interface INotificationStore
{
    Task<IReadOnlyList<NotificationDto>> ListAsync(int? accountId, bool? unreadOnly, int? limit, string? cursor, CancellationToken ct);
    Task<NotificationDto?> GetByIdAsync(string id, CancellationToken ct);
    Task<NotificationDto> UpsertAsync(NotificationDto dto, CancellationToken ct);
    Task<int> CountUnreadAsync(int accountId, CancellationToken ct);
    Task<bool> MarkReadAsync(string id, int expectedAccountId, CancellationToken ct);
    Task<bool> ExistsByDedupeKeyAsync(string dedupeKey, CancellationToken ct);
    Task<string?> GetCursorForAccountAsync(int accountId, DateTimeOffset since, CancellationToken ct);
    Task<bool> CanOpenAppointmentAsync(int accountId, string appointmentRef, CancellationToken ct);
}

/// <summary>
/// Realtime push tới client đang mở app/web. Bản cài đặt SignalR nằm ở tầng Api
/// (`SignalRRealtimeNotifier`); tách interface để unit test được mà không cần SignalR runtime.
/// </summary>
public interface IRealtimeNotifier
{
    Task SendToAccountAsync(int accountId, string method, object payload, CancellationToken ct = default);
    Task SendToStaffBranchAsync(int branchId, string method, object payload, CancellationToken ct = default);
    /// <summary>Chỉ tới nhân viên được xử lý yêu cầu hỗ trợ ở chi nhánh này (quyền appointments.support.handle).</summary>
    Task SendToSupportHandlersAsync(int branchId, string method, object payload, CancellationToken ct = default);
    /// <summary>Tới nhân viên xem được hàng chờ của chi nhánh (cả chi nhánh) và bác sĩ <paramref name="dentistId"/> (employee id) xem lượt của mình.</summary>
    Task SendToReceptionQueueAsync(int branchId, int dentistId, string method, object payload, CancellationToken ct = default);
    Task SendToAllAsync(string method, object payload, CancellationToken ct = default);
}

// Kênh gửi ra ngoài hệ thống (push Firebase...). Bản cài đặt ở Infrastructure.
public sealed record ExternalDeliveryResult(bool Delivered, string? ProviderMessageId, string? Error);
public interface IExternalNotificationAdapter
{
    Task<ExternalDeliveryResult> SendAsync(NotificationChannel channel, NotificationDto notification, CancellationToken ct);
}

// Thiết bị nhận push của app mobile. Một token chỉ thuộc một tài khoản: đăng ký lại token đã có sẽ chuyển nó
// sang tài khoản đang đăng nhập. Token hoặc nền tảng không hợp lệ -> 400 MSG07.
public interface IPushDeviceService
{
    Task RegisterAsync(int accountId, string? token, string? platform, CancellationToken ct);
    Task RemoveAsync(int accountId, string? token, CancellationToken ct);
}

// Chi nhánh mà tài khoản nhân viên đang được phân công (thành viên và chi nhánh còn hoạt động),
// dùng để hub realtime cho nhân viên vào đúng group staff:branch:{id}.
public interface IStaffBranchQuery
{
    Task<IReadOnlyList<int>> ActiveBranchIdsAsync(int accountId, CancellationToken ct);
}
