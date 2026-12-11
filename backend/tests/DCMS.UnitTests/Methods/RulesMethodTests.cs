using DCMS.Domain.Common;
using DCMS.Domain.Features.Appointments;
using DCMS.Domain.Features.Authentication;
using DCMS.Domain.Features.Examinations;
using DCMS.Domain.Features.FamilyMembers;
using DCMS.Domain.Features.Finance;
using DCMS.Domain.Features.PatientLinks;
using DCMS.Domain.Features.Patients;
using DCMS.Domain.Features.Prescriptions;
using DCMS.Domain.Features.Scheduling;
using DCMS.Domain.Features.SystemSettings;
using DCMS.Domain.Features.Treatment;
using DCMS.Domain.Features.Visits;
using Xunit;

namespace DCMS.UnitTests.Methods;

/// <summary>Method-level tests of the pure domain rules: AppointmentRules, TreatmentPlanRules, TreatmentSheetRules, TreatmentItemRules.</summary>
public sealed class RulesMethodTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 10, 2, 0, 0, TimeSpan.Zero);

    // ---------- AppointmentRules.PublicLeadTimeValid ----------
    [Theory]
    [InlineData("UT-RUL-01 Cách 59 phút (dưới 60)", 59, false)]
    [InlineData("UT-RUL-02 Đúng 60 phút (biên)", 60, true)]
    [InlineData("UT-RUL-03 Cách 61 phút", 61, true)]
    [InlineData("UT-RUL-04 Quá khứ", -5, false)]
    public void PublicLeadTimeValid(string caseName, int minutes, bool expected) =>
        Assert.Equal(expected, AppointmentRules.PublicLeadTimeValid(Now, Now.AddMinutes(minutes)));

    // ---------- AppointmentRules.CanSelfService ----------
    [Theory]
    [InlineData("UT-RUL-05 Confirmed, còn 11h59", "Confirmed", 719, false)]
    [InlineData("UT-RUL-06 Confirmed, đúng 12h (biên)", "Confirmed", 720, true)]
    [InlineData("UT-RUL-07 Confirmed, còn 48h", "Confirmed", 2880, true)]
    [InlineData("UT-RUL-08 Cancelled, còn 48h", "Cancelled", 2880, false)]
    [InlineData("UT-RUL-09 CheckedIn, còn 48h", "CheckedIn", 2880, false)]
    [InlineData("UT-RUL-10 NoShow, còn 48h", "NoShow", 2880, false)]
    public void CanSelfService(string caseName, string status, int minutes, bool expected) =>
        Assert.Equal(expected, AppointmentRules.CanSelfService(status, Now.AddMinutes(minutes), Now));

    // ---------- AppointmentBookingInfo.Phone / Email ----------
    [Theory]
    [InlineData("UT-RUL-11 Liên hệ là số điện thoại", "0987654321", "0987654321", null)]
    [InlineData("UT-RUL-12 Liên hệ là email", "a@b.vn", null, "a@b.vn")]
    [InlineData("UT-RUL-13 Liên hệ rỗng", "", null, null)]
    [InlineData("UT-RUL-14 Liên hệ null", null, null, null)]
    public void BookingInfo_splits_contact_into_phone_or_email(string caseName, string? contact, string? phone, string? email)
    {
        var info = new AppointmentBookingInfo { BookerContact = contact };
        Assert.Equal(phone, info.Phone());
        Assert.Equal(email, info.Email());
    }

    // ---------- TreatmentPlanRules.Gross ----------
    [Theory]
    [InlineData("UT-RUL-15 1 x 600.000", "1", 600000, 600000)]
    [InlineData("UT-RUL-16 0,5 x 1.001 = 500,5 làm tròn lên", "0.5", 1001, 501)]
    [InlineData("UT-RUL-17 0,5 x 1.000 = 500", "0.5", 1000, 500)]
    [InlineData("UT-RUL-18 Số lượng 0", "0", 500000, 0)]
    public void Gross_rounds_half_away_from_zero(string caseName, string quantity, long price, long expected) =>
        Assert.Equal(expected, TreatmentPlanRules.Gross(decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), price));

    [Fact]
    public void Gross_UT_RUL_19_overflow_throws() =>
        Assert.Throws<OverflowException>(() => TreatmentPlanRules.Gross(decimal.MaxValue, long.MaxValue));

    // ---------- TreatmentPlanRules.Discount ----------
    [Theory]
    [InlineData("UT-RUL-20 Fixed 300.000 trên 1.000.000", 1000000, "Fixed", "300000", 300000)]
    [InlineData("UT-RUL-21 Fixed bằng đúng gross (biên)", 1000000, "Fixed", "1000000", 1000000)]
    [InlineData("UT-RUL-22 Percent 10% trên 1.000.000", 1000000, "Percent", "10", 100000)]
    [InlineData("UT-RUL-23 Percent 100% (biên)", 1000000, "Percent", "100", 1000000)]
    [InlineData("UT-RUL-24 Percent 33,3% làm tròn", 1000, "Percent", "33.3", 333)]
    [InlineData("UT-RUL-25 Percent 0,05% của 1.000 = 0,5 làm tròn lên", 1000, "Percent", "0.05", 1)]
    public void Discount_valid(string caseName, long gross, string type, string value, long expected) =>
        Assert.Equal(expected, TreatmentPlanRules.Discount(gross, type, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("UT-RUL-26 gross âm", -1L, "Fixed", "1")]
    [InlineData("UT-RUL-27 Loại giảm giá lạ", 1000L, "Other", "1")]
    [InlineData("UT-RUL-28 Giá trị 0", 1000L, "Fixed", "0")]
    [InlineData("UT-RUL-29 Giá trị âm", 1000L, "Percent", "-5")]
    [InlineData("UT-RUL-30 Fixed có phần thập phân", 1000L, "Fixed", "10.5")]
    [InlineData("UT-RUL-31 Percent trên 100", 1000L, "Percent", "100.01")]
    [InlineData("UT-RUL-32 Fixed lớn hơn gross", 1000L, "Fixed", "1001")]
    public void Discount_invalid_throws(string caseName, long gross, string type, string value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TreatmentPlanRules.Discount(gross, type, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    // ---------- TreatmentSheetRules.IsFdi ----------
    [Theory]
    [InlineData("UT-RUL-33 Răng vĩnh viễn 11", 11, true)]
    [InlineData("UT-RUL-34 Răng vĩnh viễn 48 (biên trên)", 48, true)]
    [InlineData("UT-RUL-35 Răng 49 (quá 8)", 49, false)]
    [InlineData("UT-RUL-36 Răng 10 (số cuối 0)", 10, false)]
    [InlineData("UT-RUL-37 Răng sữa 51", 51, true)]
    [InlineData("UT-RUL-38 Răng sữa 85 (biên trên)", 85, true)]
    [InlineData("UT-RUL-39 Răng sữa 86 (quá 5)", 86, false)]
    [InlineData("UT-RUL-40 Nhóm 9x", 91, false)]
    [InlineData("UT-RUL-41 Số 0", 0, false)]
    [InlineData("UT-RUL-42 Số một chữ số", 5, false)]
    public void IsFdi(string caseName, int tooth, bool expected) => Assert.Equal(expected, TreatmentSheetRules.IsFdi(tooth));

    // ---------- TreatmentSheetRules.ValidQuantity ----------
    [Theory]
    [InlineData("UT-RUL-43 Số lượng 0", "0", "răng", false)]
    [InlineData("UT-RUL-44 Số lượng âm", "-1", "răng", false)]
    [InlineData("UT-RUL-45 4 chữ số thập phân", "1.0001", "ml", false)]
    [InlineData("UT-RUL-46 3 chữ số thập phân, đơn vị ml", "1.125", "ml", true)]
    [InlineData("UT-RUL-47 Đơn vị răng, số lẻ", "1.5", "răng", false)]
    [InlineData("UT-RUL-48 Đơn vị hàm, số lẻ", "0.5", "hàm", false)]
    [InlineData("UT-RUL-49 Đơn vị lần, số lẻ", "2.5", "lần", false)]
    [InlineData("UT-RUL-50 Đơn vị gói, số lẻ", "2.5", "gói", false)]
    [InlineData("UT-RUL-51 Đơn vị răng, số nguyên", "3", "răng", true)]
    [InlineData("UT-RUL-52 Đơn vị khác, số lẻ", "2.5", "ống", true)]
    public void ValidQuantity(string caseName, string quantity, string unit, bool expected) =>
        Assert.Equal(expected, TreatmentSheetRules.ValidQuantity(decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), unit));

    // ---------- TreatmentSheetRules.RegionWithinScope ----------
    [Theory]
    [InlineData("UT-RUL-53 Giống hệt nhau (kể cả chữ)", "Hàm trên", "Hàm trên", true)]
    [InlineData("UT-RUL-54 Giống nhau sau khi cắt khoảng trắng", " Hàm trên ", "Hàm trên", true)]
    [InlineData("UT-RUL-55 Cả hai đều null", null, null, true)]
    [InlineData("UT-RUL-56 Thực hiện là tập con của kế hoạch", "11,12,13", "12", true)]
    [InlineData("UT-RUL-57 Thực hiện nằm ngoài kế hoạch", "11,12", "13", false)]
    [InlineData("UT-RUL-58 Thực hiện thêm răng ngoài kế hoạch", "11", "11 12", false)]
    [InlineData("UT-RUL-59 Kế hoạch không phải mã răng", "Hàm trên", "11", false)]
    [InlineData("UT-RUL-60 Kế hoạch rỗng, thực hiện có răng", null, "11", false)]
    [InlineData("UT-RUL-61 Kế hoạch có răng, thực hiện rỗng", "11", "", false)]
    [InlineData("UT-RUL-62 Mã răng không hợp lệ (19)", "19", "19 ", true)]
    [InlineData("UT-RUL-63 Mã răng không hợp lệ trong tập con", "19,11", "19", false)]
    public void RegionWithinScope(string caseName, string? agreed, string? actual, bool expected) =>
        Assert.Equal(expected, TreatmentSheetRules.RegionWithinScope(agreed, actual));

    // ---------- TreatmentItemRules ----------
    private static readonly DateOnly Today = new(2026, 11, 3);

    [Theory]
    [InlineData("UT-RUL-64 Hạng mục chưa hoàn thành", false, true)]
    [InlineData("UT-RUL-65 Hạng mục đã hoàn thành", true, false)]
    public void IsPendingForBooking(string caseName, bool completed, bool expected) =>
        Assert.Equal(expected, TreatmentItemRules.IsPendingForBooking(new TreatmentItem { DisplayCompleted = completed }));

    [Fact]
    public void PlannedTarget_UT_RUL_66_returns_estimated_start_or_null()
    {
        Assert.Equal(Today, TreatmentItemRules.PlannedTarget(new TreatmentItem { EstimatedStart = Today }));
        Assert.Null(TreatmentItemRules.PlannedTarget(new TreatmentItem()));
    }

    [Theory]
    [InlineData("UT-RUL-67 Kế hoạch trong tương lai xa: giữ nguyên cửa sổ", 30, 26, 30, 34)]
    [InlineData("UT-RUL-68 Đầu cửa sổ trùng hôm nay (biên)", 4, 0, 4, 8)]
    [InlineData("UT-RUL-69 Trong cửa sổ: cắt phần quá khứ, target giữ nguyên", 2, 0, 2, 6)]
    [InlineData("UT-RUL-70 Target đã qua nhưng chưa quá hạn: target = hôm nay", -2, 0, 0, 2)]
    [InlineData("UT-RUL-71 Quá hạn đúng 4 ngày (biên): vẫn còn hôm nay", -4, 0, 0, 0)]
    [InlineData("UT-RUL-72 Quá hạn 5 ngày: coi như dời sang hôm nay", -5, 0, 0, 4)]
    public void BookingWindow(string caseName, int plannedOffset, int fromOffset, int targetOffset, int toOffset)
    {
        var window = TreatmentItemRules.BookingWindow(new TreatmentItem { EstimatedStart = Today.AddDays(plannedOffset) }, Today);
        Assert.Equal((Today.AddDays(fromOffset), Today.AddDays(targetOffset), Today.AddDays(toOffset)), window);
    }

    // ---------- ClinicTime (UTC+7) ----------
    [Theory]
    [InlineData("UT-RUL-73 16:59 UTC vẫn là ngày hôm đó ở phòng khám", 16, 59, 10)]
    [InlineData("UT-RUL-74 17:00 UTC đã sang ngày hôm sau (biên)", 17, 0, 11)]
    public void ClinicTime_DateOf(string caseName, int hour, int minute, int expectedDay) =>
        Assert.Equal(new DateOnly(2030, 1, expectedDay), DCMS.Domain.Common.ClinicTime.DateOf(new DateTimeOffset(2030, 1, 10, hour, minute, 0, TimeSpan.Zero)));

    [Fact]
    public void ClinicTime_UT_RUL_75_StartOfDay_is_17h_utc_the_previous_day() =>
        Assert.Equal(new DateTimeOffset(2030, 1, 9, 17, 0, 0, TimeSpan.Zero), DCMS.Domain.Common.ClinicTime.StartOfDay(new DateOnly(2030, 1, 10)));

    // ---------- TreatmentPlanRules: giảm giá trên dòng phiếu ----------
    [Theory]
    [InlineData("UT-RUL-76 VND là giảm số tiền cố định", "VND", "Fixed")]
    [InlineData("UT-RUL-77 Percent giữ nguyên", "Percent", "Percent")]
    [InlineData("UT-RUL-78 Không có loại", null, null)]
    public void DiscountKind(string caseName, string? type, string? expected) =>
        Assert.Equal(expected, TreatmentPlanRules.DiscountKind(type));

    [Theory]
    [InlineData("UT-RUL-79 Giá trị 0 là không giảm, kể cả loại lạ", 100000, "Abc", "0", 0L)]
    [InlineData("UT-RUL-80 Giảm cố định hợp lệ", 100000, "Fixed", "20000", 20000L)]
    [InlineData("UT-RUL-81 Giảm phần trăm hợp lệ", 100000, "Percent", "12.5", 12500L)]
    [InlineData("UT-RUL-82 Giảm đúng bằng thành tiền (biên)", 100000, "Fixed", "100000", 100000L)]
    [InlineData("UT-RUL-83 Giá trị âm", 100000, "Fixed", "-1", null)]
    [InlineData("UT-RUL-84 Loại không hỗ trợ", 100000, "Abc", "10", null)]
    [InlineData("UT-RUL-85 Thiếu loại", 100000, null, "10", null)]
    [InlineData("UT-RUL-86 Số tiền cố định có phần lẻ", 100000, "Fixed", "10.5", null)]
    [InlineData("UT-RUL-87 Trên 100 %", 100000, "Percent", "100.01", null)]
    [InlineData("UT-RUL-88 Lớn hơn thành tiền", 100000, "Fixed", "100001", null)]
    public void CheckedDiscount(string caseName, long gross, string? type, string value, long? expected) =>
        Assert.Equal(expected, TreatmentPlanRules.CheckedDiscount(gross, type, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("UT-RUL-89 Có giảm giá mà không có lý do", 10, null, true)]
    [InlineData("UT-RUL-90 Lý do chỉ toàn khoảng trắng", 10, "   ", true)]
    [InlineData("UT-RUL-91 Có giảm giá và có lý do", 10, "Khách quen", false)]
    [InlineData("UT-RUL-92 Không giảm giá thì không cần lý do", 0, null, false)]
    public void DiscountNeedsReason(string caseName, int value, string? reason, bool expected) =>
        Assert.Equal(expected, TreatmentPlanRules.DiscountNeedsReason(value, reason));

    [Fact]
    public void UnitPriceFromCost_UT_RUL_93_divides_the_total_by_the_quantity() =>
        Assert.Equal(150000, TreatmentPlanRules.UnitPriceFromCost(300000, 2));

    [Fact]
    public void ItemDiscount_UT_RUL_94_uses_the_stored_discount_or_zero()
    {
        var item = new TreatmentItem { Quantity = 2, AgreedUnitPriceVnd = 100000 };
        Assert.Equal((200000, 0), (TreatmentPlanRules.ItemGross(item), TreatmentPlanRules.ItemDiscount(item)));
        item.DiscountType = "Percent"; item.DiscountValue = 10;
        Assert.Equal(20000, TreatmentPlanRules.ItemDiscount(item));
        item.DiscountType = "VND"; // only stored kinds count
        Assert.Equal(0, TreatmentPlanRules.ItemDiscount(item));
    }

    // ---------- TreatmentSheetRules.RowWithinLimits / JoinRegions ----------
    private static bool Row(int serviceId = 1, int dentistId = 1, string quantity = "1", long cost = 100000, long? unitPrice = null,
        string? note = null, string? region = null, string[]? regions = null, int? minutes = null, string? labWork = null) =>
        TreatmentSheetRules.RowWithinLimits(serviceId, dentistId, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture),
            cost, unitPrice, note, region, regions, minutes, labWork);

    [Fact]
    public void RowWithinLimits_UT_RUL_95_accepts_a_normal_row() =>
        Assert.True(Row(quantity: "2", cost: 200000, regions: ["11", "12"], minutes: 30, note: "ghi chú"));

    [Fact]
    public void RowWithinLimits_UT_RUL_96_rejects_each_limit()
    {
        Assert.False(Row(serviceId: 0));
        Assert.False(Row(dentistId: 0));
        Assert.False(Row(quantity: "0"));
        Assert.False(Row(quantity: "1.0001"));                 // more than 3 decimals
        Assert.False(Row(cost: -1));
        Assert.False(Row(unitPrice: 1_000_000_000_001L));
        Assert.False(Row(minutes: 0));
        Assert.False(Row(minutes: 481));
        Assert.False(Row(note: new string('a', 1001)));
        Assert.False(Row(labWork: new string('a', 1001)));
        Assert.False(Row(region: new string('a', 81)));
        Assert.False(Row(regions: ["19"]));                     // not an FDI tooth
        Assert.False(Row(regions: ["abc"]));
        Assert.False(Row(regions: Enumerable.Repeat("11", 33).ToArray()));
        Assert.False(Row(quantity: "3", cost: 100000));         // 100000 / 3 is not a whole unit price
        Assert.True(Row(quantity: "3", cost: 100000, unitPrice: 33333)); // an explicit unit price lifts that check
    }

    [Fact]
    public void JoinRegions_UT_RUL_97_joins_with_comma_space() =>
        Assert.Equal(("11, 12", ""), (TreatmentSheetRules.JoinRegions(["11", "12"]), TreatmentSheetRules.JoinRegions(null)));

    // ---------- TreatmentDossierRules ----------
    [Theory]
    [InlineData("UT-RUL-98 Hoàn thành đúng thỏa thuận, không cần lý do", "CompletedAsAgreed", null, true)]
    [InlineData("UT-RUL-99 Hoàn thành phạm vi đã sửa cần lý do", "CompletedRevisedScope", null, false)]
    [InlineData("UT-RUL-100 Dừng giữa chừng có lý do", "StoppedIncomplete", "Khách chuyển nơi khác", true)]
    [InlineData("UT-RUL-101 Lý do quá 1000 ký tự", "CompletedAsAgreed", "LONG", false)]
    public void CloseReasonValid(string caseName, string outcome, string? reason, bool expected) =>
        Assert.Equal(expected, TreatmentDossierRules.CloseReasonValid(outcome, reason == "LONG" ? new string('a', 1001) : reason));

    [Fact]
    public void Close_UT_RUL_102_outcomes_and_resulting_state()
    {
        Assert.True(TreatmentDossierRules.IsCloseOutcome("CompletedRevisedScope"));
        Assert.False(TreatmentDossierRules.IsCloseOutcome("Completed"));
        Assert.False(TreatmentDossierRules.IsCloseOutcome(null));
        Assert.Equal("Stopped", TreatmentDossierRules.StateAfterClose("StoppedIncomplete"));
        Assert.Equal("Completed", TreatmentDossierRules.StateAfterClose("CompletedAsAgreed"));
    }

    [Theory]
    [InlineData("UT-RUL-103 Hồ sơ đã hoàn thành được mở lại", "Completed", true)]
    [InlineData("UT-RUL-104 Hồ sơ đã dừng được mở lại", "Stopped", true)]
    [InlineData("UT-RUL-105 Hồ sơ đang mở", "Open", false)]
    [InlineData("UT-RUL-106 Hồ sơ đã hủy", "Cancelled", false)]
    public void CanReopen(string caseName, string state, bool expected) =>
        Assert.Equal(expected, TreatmentDossierRules.CanReopen(state));

    [Fact]
    public void ReopenReasonValid_UT_RUL_107_requires_1_to_1000_characters() =>
        Assert.Equal((false, true, false), (TreatmentDossierRules.ReopenReasonValid(null), TreatmentDossierRules.ReopenReasonValid("Bổ sung"),
            TreatmentDossierRules.ReopenReasonValid(new string('a', 1001))));

    [Fact]
    public void SheetActions_UT_RUL_108_depend_on_state_and_permissions()
    {
        string[] all = ["treatment.items.update", "treatment.actuals.create", "treatment.dossiers.update"];
        Assert.Equal(["Draft", "Decide", "Perform", "Close"], TreatmentDossierRules.SheetActions("Open", all));
        Assert.Equal(["Draft"], TreatmentDossierRules.SheetActions("Open", ["treatment.plan.manage"]));
        Assert.Empty(TreatmentDossierRules.SheetActions("Open", ["treatment.read"]));
        Assert.Equal(["Reopen"], TreatmentDossierRules.SheetActions("Completed", all));
        Assert.Empty(TreatmentDossierRules.SheetActions("Cancelled", all));
        Assert.Empty(TreatmentDossierRules.SheetActions("Completed", ["treatment.items.update"]));
    }

    // ---------- CareTaskStatuses ----------
    [Theory]
    [InlineData("UT-RUL-109 Đang mở", "Open", false)]
    [InlineData("UT-RUL-110 Đang xử lý", "InProgress", false)]
    [InlineData("UT-RUL-111 Đã xong", "Done", true)]
    [InlineData("UT-RUL-112 Đã hủy", "Cancelled", true)]
    public void CareTaskIsFinished(string caseName, string status, bool expected) =>
        Assert.Equal(expected, CareTaskStatuses.IsFinished(status));

    // ---------- LabOrderRules ----------
    private static readonly DateOnly Ordered = new(2030, 1, 10);
    private static bool LabOrder(string? work = "Mão sứ", DateOnly? due = null, DateOnly? delivered = null, int quantity = 1,
        long total = 500000, long paid = 0, string? code = null) =>
        LabOrderRules.OrderValid(code, work, null, null, null, Ordered, due, delivered, quantity, total, paid);

    [Fact]
    public void LabOrderValid_UT_RUL_113_checks_header_limits()
    {
        Assert.True(LabOrder(due: Ordered.AddDays(7), delivered: Ordered));
        Assert.False(LabOrder(work: null));
        Assert.False(LabOrder(work: new string('a', 161)));
        Assert.False(LabOrder(code: new string('a', 41)));
        Assert.False(LabOrder(due: Ordered.AddDays(-1)));        // due before ordered
        Assert.False(LabOrder(delivered: Ordered.AddDays(-1)));
        Assert.False(LabOrder(quantity: 0));
        Assert.False(LabOrder(quantity: 1000));
        Assert.False(LabOrder(paid: 500001));                    // paid more than the fee
        Assert.False(LabOrder(total: -1));
        Assert.False(LabOrderRules.OrderValid(null, "Mão", null, null, null, new DateOnly(1999, 12, 31), null, null, 1, 0, 0));
    }

    private static bool LabSpec(string? margin = null, string[]? shapes = null, bool child = false, string[]? teeth = null,
        Dictionary<string, string>? shade = null) =>
        LabOrderRules.SpecValid(margin, null, null, shapes ?? [], child, teeth ?? [], shade ?? []);

    [Fact]
    public void LabSpecValid_UT_RUL_114_checks_margins_teeth_shapes_and_shade()
    {
        Assert.True(LabSpec(margin: "Vai", shapes: ["ovoid"], teeth: ["11", "48"], shade: new() { ["1"] = "A2" }));
        Assert.True(LabSpec(margin: ""));                      // a blank margin means none
        Assert.False(LabSpec(margin: " Vai"));                 // margins are checked as typed
        Assert.False(LabSpec(shapes: ["ovoid", "ovoid"]));
        Assert.False(LabSpec(shapes: ["round"]));
        Assert.False(LabSpec(teeth: ["11", "11"]));
        Assert.False(LabSpec(teeth: ["51"]));                  // primary tooth on an adult order
        Assert.True(LabSpec(child: true, teeth: ["51", "85"]));
        Assert.False(LabSpec(child: true, teeth: ["11"]));
        Assert.False(LabSpec(shade: new() { ["7"] = "A2" }));
        Assert.False(LabSpec(shade: new() { ["1"] = new string('a', 21) }));
    }

    [Theory]
    [InlineData("UT-RUL-115 Không có phí labo", 0, 100, 0, "NoFee")]
    [InlineData("UT-RUL-116 Chưa trả", 500000, 0, 0, "Unpaid")]
    [InlineData("UT-RUL-117 Trả một phần", 500000, 200000, 200000, "Partial")]
    [InlineData("UT-RUL-118 Trả đủ", 500000, 500000, 500000, "Paid")]
    [InlineData("UT-RUL-119 Trả dư bị giới hạn bằng phí", 500000, 600000, 500000, "Paid")]
    public void LabPatientPayment(string caseName, long total, long paid, long expectedPaid, string expectedStatus) =>
        Assert.Equal((expectedPaid, expectedStatus), LabOrderRules.PatientPayment(total, paid));

    [Theory]
    [InlineData("UT-RUL-120 Đã quá hạn, còn ở labo", "Sent", -1, true)]
    [InlineData("UT-RUL-121 Đúng hạn hôm nay (biên)", "Sent", 0, false)]
    [InlineData("UT-RUL-122 Quá hạn nhưng đã nhận về", "Received", -1, false)]
    [InlineData("UT-RUL-123 Quá hạn, đang làm lại", "Rework", -1, true)]
    public void LabIsOverdue(string caseName, string status, int dueOffset, bool expected) =>
        Assert.Equal(expected, LabOrderStatus.IsOverdue(status, Ordered.AddDays(dueOffset), Ordered));

    [Fact]
    public void LabMoveTo_UT_RUL_124_keeps_the_dates_in_step_with_the_status()
    {
        var at = new DateTimeOffset(2030, 1, 10, 3, 0, 0, TimeSpan.Zero);
        var order = new LabOrder { DeliveredOn = Ordered.AddDays(-3), Spec = new LabOrderSpec { Teeth = ["11"] } };
        order.MoveTo(LabOrderStatus.Sent, Ordered, at, 9, "gửi");
        Assert.Equal((LabOrderStatus.Sent, 2, (DateOnly?)Ordered, (DateOnly?)null, (DateOnly?)null),
            (order.Status, order.Version, order.Spec.SentOn, order.Spec.ReceivedOn, order.DeliveredOn));
        Assert.Equal(["11"], order.Spec.Teeth);                // the rest of the spec is kept
        order.MoveTo(LabOrderStatus.Received, Ordered.AddDays(5), at, 9, null);
        Assert.Equal(((DateOnly?)Ordered, (DateOnly?)Ordered.AddDays(5)), (order.Spec.SentOn, order.Spec.ReceivedOn));
        order.MoveTo(LabOrderStatus.Delivered, Ordered.AddDays(6), at, 9, null);
        Assert.Equal(Ordered.AddDays(6), order.DeliveredOn);
        order.MoveTo(LabOrderStatus.Rework, Ordered.AddDays(7), at, 9, null);
        Assert.Equal(((DateOnly?)Ordered, (DateOnly?)null, (DateOnly?)null), (order.Spec.SentOn, order.Spec.ReceivedOn, order.DeliveredOn));
        Assert.Equal(["NotSent", "Sent", "Received", "Delivered"], order.StatusLogs.Select(x => x.FromStatus));
        Assert.Equal(("gửi", 9), (order.StatusLogs[0].Note, order.StatusLogs[0].ChangedBy));
    }

    [Fact]
    public void LabMoveTo_UT_RUL_125_delivery_keeps_a_typed_delivery_date()
    {
        var order = new LabOrder { Status = LabOrderStatus.Received, DeliveredOn = Ordered.AddDays(2) };
        order.MoveTo(LabOrderStatus.Delivered, Ordered.AddDays(4), DateTimeOffset.UnixEpoch, 1, null);
        Assert.Equal(Ordered.AddDays(2), order.DeliveredOn);
    }

    // ---------- TreatmentTemplateRules ----------
    [Fact]
    public void TemplateName_UT_RUL_126_trims_and_limits_to_160() =>
        Assert.Equal(("Niềng răng", null, null), (TreatmentTemplateRules.CleanName("  Niềng răng "), TreatmentTemplateRules.CleanName("   "),
            TreatmentTemplateRules.CleanName(new string('a', 161))));

    [Theory]
    [InlineData("UT-RUL-127 Dòng hợp lệ", 30, null, "500000", null)]
    [InlineData("UT-RUL-128 Thời lượng 0 phút", 0, null, "500000", "estimatedMinutes")]
    [InlineData("UT-RUL-129 Thời lượng quá 480 phút", 481, null, "500000", "estimatedMinutes")]
    [InlineData("UT-RUL-130 Ghi chú quá 1000 ký tự", 30, "LONG", "500000", "note")]
    [InlineData("UT-RUL-131 Chi phí có phần lẻ", 30, null, "1000.5", "costVnd")]
    [InlineData("UT-RUL-132 Chi phí âm", 30, null, "-1", "costVnd")]
    [InlineData("UT-RUL-133 Chi phí vượt trần", 30, null, "1000000000000", "costVnd")]
    public void TemplateRowError(string caseName, int minutes, string? note, string cost, string? expected) =>
        Assert.Equal(expected, TreatmentTemplateRules.RowError(minutes, note == "LONG" ? new string('a', 1001) : note,
            decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture)));

    // ---------- ClinicalFeeRules ----------
    [Theory]
    [InlineData("UT-RUL-134 Miễn phí", "0", "lần", "NotRequested")]
    [InlineData("UT-RUL-135 Tính theo gói", "100000", "gói", "NeedsRule")]
    [InlineData("UT-RUL-136 Có giá, đơn vị thường: phải tạo phí", "100000", "răng", null)]
    public void FeeStatusWithoutCharge(string caseName, string price, string unit, string? expected) =>
        Assert.Equal(expected, ClinicalFeeRules.StatusWithoutCharge(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), unit));

    [Theory]
    // Item of 3 teeth with an approved discount of 100 000.
    [InlineData("UT-RUL-137 Lần đầu làm 1/3: chia theo tỉ lệ", 0, 0, 1, 300000, 33333)]
    [InlineData("UT-RUL-138 Lần cuối nhận phần còn lại", 66666, 2, 1, 300000, 33334)]
    [InlineData("UT-RUL-139 Làm cả 3 một lần: nhận hết", 0, 0, 3, 900000, 100000)]
    [InlineData("UT-RUL-140 Không vượt thành tiền của lần này", 0, 0, 3, 50000, 50000)]
    [InlineData("UT-RUL-141 Đã dùng hết thì không còn", 100000, 1, 1, 300000, 0)]
    public void DiscountShare(string caseName, long used, int performedBefore, int quantity, long gross, long expected) =>
        Assert.Equal(expected, ClinicalFeeRules.DiscountShare(100000, used, 3, performedBefore, quantity, gross));

    [Fact]
    public void ClampDiscount_UT_RUL_142_stays_between_zero_and_gross() =>
        Assert.Equal((0L, 500L, 1000L), (ClinicalFeeRules.ClampDiscount(1000, -5), ClinicalFeeRules.ClampDiscount(1000, 500), ClinicalFeeRules.ClampDiscount(1000, 2000)));

    // ---------- PatientRules.AgeOn ----------
    [Theory]
    [InlineData("UT-RUL-143 Sinh nhật đúng hôm nay (biên)", "2000-01-10", 30)]
    [InlineData("UT-RUL-144 Ngày mai mới sinh nhật", "2000-01-11", 29)]
    [InlineData("UT-RUL-145 Sinh 29/2, xét ngày 1/3 năm thường: đã qua sinh nhật", "2000-02-29", 30, "2030-03-01")]
    public void AgeOn(string caseName, string birth, int expected, string? today = null) =>
        Assert.Equal(expected, DCMS.Domain.Features.Patients.PatientRules.AgeOn(DateOnly.Parse(birth),
            today == null ? Ordered : DateOnly.Parse(today)));

    [Fact]
    public void AgeOn_UT_RUL_146_without_birth_date_is_null() =>
        Assert.Null(DCMS.Domain.Features.Patients.PatientRules.AgeOn(null, Ordered));

    // ---------- AppointmentRules (đặt lịch, đổi/huỷ, vắng mặt) ----------
    // Now = 2030-01-10 02:00 UTC = 09:00 giờ phòng khám.
    [Theory]
    [InlineData("UT-RUL-147 Nhân viên đặt trong 60 phút, không có lý do ngoại lệ", 30, false, false)]
    [InlineData("UT-RUL-148 Nhân viên đặt trong 60 phút, có lý do ngoại lệ", 30, true, true)]
    [InlineData("UT-RUL-149 Nhân viên đặt đúng 60 phút (biên)", 60, false, true)]
    public void StaffLeadTimeValid(string caseName, int minutes, bool hasExceptionReason, bool expected) =>
        Assert.Equal(expected, AppointmentRules.StaffLeadTimeValid(Now, Now.AddMinutes(minutes), hasExceptionReason));

    [Theory]
    [InlineData("UT-RUL-150 Confirmed, còn 48h: được tự đổi", "Confirmed", 2880, null)]
    [InlineData("UT-RUL-151 Confirmed, còn 11h59", "Confirmed", 719, "WITHIN_12H")]
    [InlineData("UT-RUL-152 Confirmed, đúng 12h (biên)", "Confirmed", 720, null)]
    [InlineData("UT-RUL-153 Đã qua giờ hẹn", "Confirmed", -1, "STARTED")]
    [InlineData("UT-RUL-154 Đã check-in dù còn 48h", "CheckedIn", 2880, "STARTED")]
    [InlineData("UT-RUL-155 Đã huỷ", "Cancelled", 2880, "NOT_CONFIRMED")]
    public void SelfServiceBlock(string caseName, string status, int minutes, string? expected)
    {
        Assert.Equal(expected, AppointmentRules.SelfServiceBlock(status, Now.AddMinutes(minutes), Now));
        // The reason shown in the app agrees with whether the change is allowed.
        Assert.Equal(expected == null, AppointmentRules.CanSelfService(status, Now.AddMinutes(minutes), Now));
    }

    [Theory]
    [InlineData("UT-RUL-156 Confirmed, chưa tới giờ: đổi được, chưa ghi vắng được", "Confirmed", 1, true, false)]
    [InlineData("UT-RUL-157 Confirmed, đúng giờ hẹn (biên): ghi vắng được", "Confirmed", 0, false, true)]
    [InlineData("UT-RUL-158 Đã check-in, quá giờ", "CheckedIn", -30, false, false)]
    [InlineData("UT-RUL-159 Đã huỷ, chưa tới giờ", "Cancelled", 60, false, false)]
    public void CanChange_and_CanMarkNoShow(string caseName, string status, int minutes, bool change, bool noShow)
    {
        Assert.Equal(change, AppointmentRules.CanChange(status, Now.AddMinutes(minutes), Now));
        Assert.Equal(noShow, AppointmentRules.CanMarkNoShow(status, Now.AddMinutes(minutes), Now));
    }

    // Booking of 60 minutes; Now = 09:00 clinic time.
    [Theory]
    [InlineData("UT-RUL-211 Hẹn 09:30 hôm nay", "Confirmed", 30, null)]
    [InlineData("UT-RUL-212 Hẹn 08:30 hôm nay, khách tới trễ trong giờ hẹn", "Confirmed", -30, null)]
    [InlineData("UT-RUL-213 Hẹn 08:00 hôm nay, vừa hết giờ (biên)", "Confirmed", -60, CheckInBlock.Ended)]
    [InlineData("UT-RUL-214 Hẹn ngày mai", "Confirmed", 1440, CheckInBlock.NotToday)]
    [InlineData("UT-RUL-215 Hẹn 23:30 hôm qua giờ phòng khám", "Confirmed", -570, CheckInBlock.NotToday)]
    [InlineData("UT-RUL-216 Đã ghi vắng mặt", "NoShow", 30, CheckInBlock.NotConfirmed)]
    [InlineData("UT-RUL-217 Đã tiếp nhận", "CheckedIn", 30, CheckInBlock.NotConfirmed)]
    public void CheckInBlocked(string caseName, string status, int minutes, CheckInBlock? expected) =>
        Assert.Equal(expected, AppointmentRules.CheckInBlocked(status, Now.AddMinutes(minutes), Now.AddMinutes(minutes + 60), Now));

    [Fact]
    public void NoShowUndoableSince_UT_RUL_160_is_clinic_midnight_in_utc() =>
        Assert.Equal(new DateTimeOffset(2030, 1, 9, 17, 0, 0, TimeSpan.Zero), AppointmentRules.NoShowUndoableSince(Now));

    [Theory]
    [InlineData("UT-RUL-161 Hẹn 08:00 hôm nay, chưa tới", "Confirmed", -60, true)]
    [InlineData("UT-RUL-162 Hẹn 00:30 hôm nay giờ phòng khám (17:30 UTC hôm trước)", "Confirmed", -510, true)]
    [InlineData("UT-RUL-163 Hẹn 23:30 hôm qua giờ phòng khám", "Confirmed", -570, false)]
    [InlineData("UT-RUL-164 Hẹn sau giờ hiện tại", "Confirmed", 30, false)]
    [InlineData("UT-RUL-165 Đã ghi vắng mặt", "NoShow", -60, false)]
    public void MissedToday(string caseName, string status, int minutes, bool expected) =>
        Assert.Equal(expected, AppointmentRules.MissedToday(status, Now.AddMinutes(minutes), Now));

    [Theory]
    [InlineData("UT-RUL-166 Khách tự đặt khám", "Self", "Standard", "App", false, false, true)]
    [InlineData("UT-RUL-167 Khách tự đặt walk-in", "Self", "WalkIn", "App", false, false, false)]
    [InlineData("UT-RUL-168 Nhân viên đặt walk-in tại quầy", "Relative", "WalkIn", "InPerson", true, false, true)]
    [InlineData("UT-RUL-169 Nhân viên dùng kênh lạ", "Self", "Standard", "Email", true, false, false)]
    [InlineData("UT-RUL-170 Tái khám có hồ sơ", "Self", "FollowUp", "Phone", true, true, true)]
    [InlineData("UT-RUL-171 Tái khám thiếu hồ sơ", "Self", "FollowUp", "Phone", true, false, false)]
    [InlineData("UT-RUL-172 Khám thường gắn hồ sơ", "Self", "Standard", "Phone", true, true, false)]
    [InlineData("UT-RUL-173 Quan hệ không hợp lệ", "Friend", "Standard", "App", false, false, false)]
    public void BookingShapeValid(string caseName, string relation, string kind, string source, bool staff, bool hasDossier, bool expected) =>
        Assert.Equal(expected, AppointmentRules.BookingShapeValid(relation, kind, source, staff, hasDossier));

    [Theory]
    [InlineData("UT-RUL-174 Walk-in tại quầy", "WalkIn", "InPerson", false, true)]
    [InlineData("UT-RUL-175 Walk-in qua điện thoại", "WalkIn", "Phone", false, false)]
    [InlineData("UT-RUL-176 Khám thường tại quầy", "Standard", "InPerson", false, false)]
    [InlineData("UT-RUL-177 Walk-in gắn hồ sơ", "WalkIn", "InPerson", true, false)]
    public void ReplacementShapeValid(string caseName, string kind, string source, bool hasDossier, bool expected) =>
        Assert.Equal(expected, AppointmentRules.ReplacementShapeValid(kind, source, hasDossier));

    // The no-show ran 08:30-09:30 clinic time (01:30-02:30 UTC), branch 1, dentist 7.
    [Theory]
    [InlineData("UT-RUL-178 Walk-in 09:00-09:30 vừa khít", "NoShow", 1, 7, 0, 30, true)]
    [InlineData("UT-RUL-179 Walk-in kéo quá giờ trống", "NoShow", 1, 7, 0, 45, false)]
    [InlineData("UT-RUL-180 Lịch gốc chưa ghi vắng", "Confirmed", 1, 7, 0, 30, false)]
    [InlineData("UT-RUL-181 Khác chi nhánh", "NoShow", 2, 7, 0, 30, false)]
    [InlineData("UT-RUL-182 Khác bác sĩ", "NoShow", 1, 8, 0, 30, false)]
    public void ReplacementFits(string caseName, string missedStatus, int branchId, int dentistId, int startMinutes, int duration, bool expected) =>
        Assert.Equal(expected, AppointmentRules.ReplacementFits(missedStatus, 1, 7, Now.AddMinutes(-30), Now.AddMinutes(30),
            branchId, dentistId, Now.AddMinutes(startMinutes), duration, Now));

    [Fact]
    public void ReplacementFits_UT_RUL_183_needs_the_freed_time_to_be_running() =>
        Assert.Equal((false, false),
            (AppointmentRules.ReplacementFits("NoShow", 1, 7, Now.AddMinutes(10), Now.AddMinutes(40), 1, 7, Now.AddMinutes(10), 30, Now),
             AppointmentRules.ReplacementFits("NoShow", 1, 7, Now.AddMinutes(-60), Now, 1, 7, Now.AddMinutes(-30), 30, Now)));

    [Theory]
    [InlineData("UT-RUL-184 Tên và số điện thoại", "An", "0987654321", null, true)]
    [InlineData("UT-RUL-185 Tên và email", "An", null, "an@example.com", true)]
    [InlineData("UT-RUL-186 Thiếu cả điện thoại và email", "An", null, null, false)]
    [InlineData("UT-RUL-187 Thiếu tên", null, "0987654321", null, false)]
    [InlineData("UT-RUL-188 Số điện thoại 9 số", "An", "098765432", null, false)]
    [InlineData("UT-RUL-189 Số điện thoại không bắt đầu bằng 0", "An", "8987654321", null, false)]
    [InlineData("UT-RUL-190 Email sai", "An", null, "an@", false)]
    [InlineData("UT-RUL-191 Điện thoại đúng nhưng email sai", "An", "0987654321", "an", false)]
    public void BookerValid(string caseName, string? name, string? phone, string? email, bool expected) =>
        Assert.Equal(expected, AppointmentRules.BookerValid(name, phone, email));

    [Fact]
    public void BookerValid_UT_RUL_192_name_up_to_100_characters() =>
        Assert.Equal((true, false), (AppointmentRules.BookerValid(new string('a', 100), "0987654321", null),
            AppointmentRules.BookerValid(new string('a', 101), "0987654321", null)));

    [Fact]
    public void BirthDateValid_UT_RUL_193_not_in_the_future() =>
        Assert.Equal((true, true, false), (AppointmentRules.BirthDateValid(null, Ordered),
            AppointmentRules.BirthDateValid(Ordered, Ordered), AppointmentRules.BirthDateValid(Ordered.AddDays(1), Ordered)));

    [Theory]
    [InlineData("UT-RUL-194 Khách chọn dịch vụ", false, true, null, null, true)]
    [InlineData("UT-RUL-195 Khách không chọn dịch vụ", false, false, "Đau răng", null, false)]
    [InlineData("UT-RUL-196 Khách ghi lý do ngoại lệ", false, true, null, "Gấp", false)]
    [InlineData("UT-RUL-197 Nhân viên chỉ ghi lý do khám", true, false, "Đau răng", null, true)]
    [InlineData("UT-RUL-198 Nhân viên thiếu cả dịch vụ và lý do", true, false, null, null, false)]
    [InlineData("UT-RUL-199 Nhân viên có dịch vụ và lý do ngoại lệ", true, true, null, "Gấp", true)]
    public void ReasonsValid(string caseName, bool staff, bool hasService, string? reason, string? exceptionReason, bool expected) =>
        Assert.Equal(expected, AppointmentRules.ReasonsValid(staff, hasService, reason, exceptionReason));

    [Fact]
    public void ReasonsValid_UT_RUL_200_length_limits() =>
        Assert.Equal((true, false, true, false),
            (AppointmentRules.ReasonsValid(true, true, new string('a', 1000), null),
             AppointmentRules.ReasonsValid(true, true, new string('a', 1001), null),
             AppointmentRules.ReasonsValid(true, true, null, new string('a', 500)),
             AppointmentRules.ReasonsValid(true, true, null, new string('a', 501))));

    // ---------- SupportRequestRules ----------
    [Theory]
    [InlineData("UT-RUL-201 Huỷ (chữ thường)", "cancel", "Cancel")]
    [InlineData("UT-RUL-202 Đổi lịch", "Change", "Change")]
    [InlineData("UT-RUL-203 Giá trị khác được coi là đổi lịch", "Reschedule", "Change")]
    public void CustomerKind(string caseName, string kind, string expected) =>
        Assert.Equal(expected, SupportRequestRules.CustomerKind(kind));

    [Theory]
    [InlineData("UT-RUL-204 Đổi lịch", "Change", true, "RESCHEDULE", "RESCHEDULE")]
    [InlineData("UT-RUL-205 Huỷ lịch", "Cancel", true, "CANCEL", "CANCEL")]
    [InlineData("UT-RUL-206 Yêu cầu chung", "General", false, "RESCHEDULE", "General")]
    public void Kind_mapping(string caseName, string kind, bool changesBooking, string action, string publicKind)
    {
        Assert.Equal(changesBooking, SupportRequestRules.ChangesBooking(kind));
        if (changesBooking) Assert.Equal(action, SupportRequestRules.ChangeAction(kind));
        Assert.Equal(publicKind, SupportRequestRules.PublicKind(kind));
    }

    [Theory]
    [InlineData("UT-RUL-207 Đang chờ, đúng phiên bản", "Pending", 3, 3, true)]
    [InlineData("UT-RUL-208 Đang chờ, phiên bản cũ", "Pending", 4, 3, false)]
    [InlineData("UT-RUL-209 Đã xử lý", "Resolved", 3, 3, false)]
    [InlineData("UT-RUL-210 Đã rút", "Withdrawn", 3, 3, false)]
    public void CanAct(string caseName, string status, int version, int expectedVersion, bool expected) =>
        Assert.Equal(expected, SupportRequestRules.CanAct(status, version, expectedVersion));

    // ---------- PaymentRules (thanh toán điều trị) ----------
    [Theory]
    [InlineData("UT-RUL-218 30% của 1 000 000", 1_000_000, 300_000)]
    [InlineData("UT-RUL-219 Làm tròn lên tới đồng: 30% của 1 001", 1_001, 301)]
    [InlineData("UT-RUL-220 30% của 10 tròn", 10, 3)]
    [InlineData("UT-RUL-221 Phí 0", 0, 0)]
    public void LabMinimumVnd(string caseName, long fee, long expected) =>
        Assert.Equal(expected, PaymentRules.LabMinimumVnd(fee));

    [Theory]
    [InlineData("UT-RUL-222 2 răng × 150 000, giảm 50 000", "2", "150000", 50_000, 250_000)]
    [InlineData("UT-RUL-223 Nửa đơn vị làm tròn .5 lên", "0.5", "333", 0, 167)]
    [InlineData("UT-RUL-224 Giảm quá thành tiền thì bằng 0", "1", "100000", 200_000, 0)]
    public void ActivityPriceVnd(string caseName, string quantity, string price, long discount, long expected) =>
        Assert.Equal(expected, PaymentRules.ActivityPriceVnd(decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), discount));

    [Theory]
    [InlineData("UT-RUL-225 Không giảm", null, null, 2_000_000)]
    [InlineData("UT-RUL-226 Giảm 10%", "Percent", "10", 1_800_000)]
    [InlineData("UT-RUL-227 Giảm số tiền cố định", "Fixed", "300000", 1_700_000)]
    [InlineData("UT-RUL-228 Dữ liệu cũ: giảm vượt thành tiền thì bằng 0", "Fixed", "5000000", 0)]
    [InlineData("UT-RUL-229 Dữ liệu cũ: phần trăm quá 100 thì bằng 0", "Percent", "150", 0)]
    public void PlannedItemVnd(string caseName, string? type, string? value, long expected) =>
        Assert.Equal(expected, PaymentRules.PlannedItemVnd(2, 1_000_000, type,
            value == null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("UT-RUL-230 Dự toán 10tr, đã trả 3tr, cọc còn 2tr", 10_000_000, 3_000_000, 2_000_000, 5_000_000)]
    [InlineData("UT-RUL-231 Đã trả và cọc vượt dự toán", 10_000_000, 8_000_000, 5_000_000, 0)]
    [InlineData("UT-RUL-232 Chưa có dự toán", 0, 0, 0, 0)]
    public void MaxAdvanceVnd(string caseName, long estimated, long paid, long advance, long expected) =>
        Assert.Equal(expected, PaymentRules.MaxAdvanceVnd(estimated, paid, advance));

    [Theory]
    [InlineData("UT-RUL-233 Trong mức tối đa (biên)", 5_000_000, 10_000_000, 5_000_000, true)]
    [InlineData("UT-RUL-234 Vượt mức tối đa", 5_000_001, 10_000_000, 5_000_000, false)]
    [InlineData("UT-RUL-235 Chưa có dự toán: không giới hạn", 99_000_000, 0, 0, true)]
    public void AdvanceWithinCap(string caseName, long amount, long estimated, long max, bool expected) =>
        Assert.Equal(expected, PaymentRules.AdvanceWithinCap(amount, estimated, max));

    [Fact]
    public void EstimatedTotalVnd_UT_RUL_236_is_the_larger_of_performed_and_planned() =>
        Assert.Equal((7L, 9L), (PaymentRules.EstimatedTotalVnd(7, 3), PaymentRules.EstimatedTotalVnd(7, 9)));

    private static readonly Guid A1 = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid A2 = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid L1 = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid L2 = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    [Fact]
    public void LinesValid_UT_RUL_237_needs_positive_distinct_lines()
    {
        Assert.True(PaymentRules.LinesValid([new(A1, 10), new(A2, 5)], []));
        Assert.True(PaymentRules.LinesValid([], [new(L1, 10)]));
        Assert.False(PaymentRules.LinesValid([], []));
        Assert.False(PaymentRules.LinesValid([new(A1, 0)], []));
        Assert.False(PaymentRules.LinesValid([new(A1, 10)], [new(L1, -1)]));
        Assert.False(PaymentRules.LinesValid([new(A1, 10), new(A1, 5)], []));
        Assert.False(PaymentRules.LinesValid([], [new(L1, 10), new(L1, 5)]));
    }

    [Fact]
    public void TotalVnd_UT_RUL_238_sums_and_reports_overflow_as_null() =>
        Assert.Equal((15L, (long?)null),
            (PaymentRules.TotalVnd([new(A1, 10)], [new(L1, 5)]).GetValueOrDefault(),
             PaymentRules.TotalVnd([new(A1, long.MaxValue)], [new(L1, 1)])));

    // Lab 1: fee 1 000 000, minimum 300 000, patient paid 100 000, still owes 900 000. Lab 2: minimum already met.
    private static readonly LabDue[] Labs =
        [new(L1, DueVnd: 900_000, PaidVnd: 100_000, MinimumVnd: 300_000), new(L2, DueVnd: 50_000, PaidVnd: 300_000, MinimumVnd: 105_000)];

    [Theory]
    [InlineData("UT-RUL-239 Chỉ trả labo, dưới mức 30%: được", false, 50_000, true)]
    [InlineData("UT-RUL-240 Trả cả dịch vụ khi labo chưa đủ 30%", true, 50_000, false)]
    [InlineData("UT-RUL-241 Trả cả dịch vụ, labo vừa đủ 30% (biên)", true, 200_000, true)]
    [InlineData("UT-RUL-242 Trả labo quá số còn nợ", false, 900_001, false)]
    public void LabPaymentValid(string caseName, bool paysServices, long labAmount, bool expected) =>
        Assert.Equal(expected, PaymentRules.LabPaymentValid(Labs, paysServices, [new(L1, labAmount)]));

    [Fact]
    public void LabPaymentValid_UT_RUL_243_rejects_unknown_and_repeated_lab_orders()
    {
        Assert.False(PaymentRules.LabPaymentValid(Labs, false, [new(A1, 10)]));
        Assert.False(PaymentRules.LabPaymentValid(Labs, false, [new(L1, 10), new(L1, 10)]));
        Assert.True(PaymentRules.LabPaymentValid(Labs, false, []));
    }

    [Theory]
    [InlineData("UT-RUL-244 Cọc 150 000: lấp 200 000 còn thiếu của labo 1 được 150 000", 150_000, 150_000)]
    [InlineData("UT-RUL-245 Cọc 1 000 000: chỉ lấy đủ phần còn thiếu 200 000", 1_000_000, 200_000)]
    [InlineData("UT-RUL-246 Cọc 0", 0, 0)]
    public void AdvanceToLabs(string caseName, long amount, long expectedToLab1)
    {
        var lines = PaymentRules.AdvanceToLabs(Labs, amount);
        Assert.Equal(expectedToLab1, lines.Where(x => x.TargetId == L1).Sum(x => x.AmountVnd));
        Assert.DoesNotContain(lines, x => x.TargetId == L2);
    }

    [Theory]
    [InlineData("UT-RUL-247 Có lý do", "Khách không đến", true)]
    [InlineData("UT-RUL-248 Thiếu lý do", "", false)]
    [InlineData("UT-RUL-249 Null", null, false)]
    public void ForfeitReasonValid(string caseName, string? reason, bool expected) =>
        Assert.Equal(expected, PaymentRules.ForfeitReasonValid(reason));

    [Fact]
    public void ForfeitReasonValid_UT_RUL_250_up_to_500_characters() =>
        Assert.Equal((true, false), (PaymentRules.ForfeitReasonValid(new string('a', 500)), PaymentRules.ForfeitReasonValid(new string('a', 501))));

    // ---------- DentalChart (sơ đồ răng FDI) ----------
    [Theory]
    [InlineData("UT-RUL-251 Răng vĩnh viễn 11", 11, true)]
    [InlineData("UT-RUL-252 Răng vĩnh viễn 48", 48, true)]
    [InlineData("UT-RUL-253 Răng sữa 85", 85, true)]
    [InlineData("UT-RUL-254 Răng sữa không có số 6", 56, false)]
    [InlineData("UT-RUL-255 Vị trí 9 không tồn tại", 19, false)]
    [InlineData("UT-RUL-256 Phần tư 9 không tồn tại", 91, false)]
    [InlineData("UT-RUL-257 Số 0", 10, false)]
    public void IsTooth(string caseName, int tooth, bool expected) =>
        Assert.Equal(expected, DCMS.Domain.Common.DentalChart.IsTooth(tooth));

    [Fact]
    public void SurfacesValid_UT_RUL_258_need_a_tooth_and_known_distinct_surfaces()
    {
        Assert.True(DCMS.Domain.Common.DentalChart.SurfacesValid(null, null));
        Assert.True(DCMS.Domain.Common.DentalChart.SurfacesValid(null, []));
        Assert.True(DCMS.Domain.Common.DentalChart.SurfacesValid(16, ["O", "M"]));
        Assert.False(DCMS.Domain.Common.DentalChart.SurfacesValid(null, ["O"]));
        Assert.False(DCMS.Domain.Common.DentalChart.SurfacesValid(16, ["O", "O"]));
        Assert.False(DCMS.Domain.Common.DentalChart.SurfacesValid(16, ["X"]));
    }

    // ---------- ExaminationRules (phiếu khám) ----------
    [Fact]
    public void DiagnosisListValid_UT_RUL_259_limits_and_duplicates()
    {
        Assert.True(ExaminationRules.DiagnosisListValid(null));
        Assert.True(ExaminationRules.DiagnosisListValid(["Sâu răng", "Viêm nướu"]));
        Assert.False(ExaminationRules.DiagnosisListValid(["Sâu răng", " sâu răng "]));
        Assert.False(ExaminationRules.DiagnosisListValid(["Sâu răng", "  "]));
        Assert.False(ExaminationRules.DiagnosisListValid(Enumerable.Range(1, 31).Select(i => $"Chẩn đoán {i}").ToArray()));
        Assert.False(ExaminationRules.DiagnosisListValid([new string('a', 2500), new string('b', 2500)]));
    }

    [Theory]
    [InlineData("UT-RUL-260 Đang chờ khám", "Queued", false, null, "start")]
    [InlineData("UT-RUL-261 Đang khám", "InProgress", false, null, "save,confirm")]
    [InlineData("UT-RUL-262 Đã xác nhận khám", "ExaminationConfirmed", true, null, "amend,complete")]
    [InlineData("UT-RUL-263 Xong lượt, chuyển điều trị", "Completed", true, "ProceedToTreatment", "handoff,amend")]
    [InlineData("UT-RUL-264 Xong lượt, chỉ tư vấn", "Completed", true, "ConsultationOnly", "amend")]
    [InlineData("UT-RUL-265 Xong lượt nhưng không có phiếu", "Completed", false, null, "")]
    [InlineData("UT-RUL-266 Lượt đã hủy", "Cancelled", true, null, "")]
    public void ExaminationActions(string caseName, string status, bool hasExamination, string? disposition, string expected) =>
        Assert.Equal(expected, string.Join(",", ExaminationRules.Actions(status, hasExamination, disposition)));

    [Theory]
    [InlineData("UT-RUL-267 Đã xác nhận khám", "ExaminationConfirmed", null, true)]
    [InlineData("UT-RUL-268 Xong lượt, chuyển điều trị", "Completed", "ProceedToTreatment", true)]
    [InlineData("UT-RUL-269 Xong lượt, hẹn tái khám", "Completed", "FollowUp", false)]
    [InlineData("UT-RUL-270 Đang khám", "InProgress", "ProceedToTreatment", false)]
    public void HandoffAllowed(string caseName, string status, string? disposition, bool expected) =>
        Assert.Equal(expected, ExaminationRules.HandoffAllowed(status, disposition));

    [Theory]
    [InlineData("UT-RUL-271 Có bệnh sử", "Present", "Tiểu đường", "Mild", true)]
    [InlineData("UT-RUL-272 Trạng thái để trống", "", null, null, true)]
    [InlineData("UT-RUL-273 Trạng thái lạ", "Maybe", null, null, false)]
    [InlineData("UT-RUL-274 Mức độ lạ", "Present", null, "Extreme", false)]
    public void FactValid(string caseName, string? state, string? detail, string? severity, bool expected) =>
        Assert.Equal(expected, ExaminationRules.FactValid(state, detail, null, severity));

    // ---------- InvestigationRules (chỉ định cận lâm sàng) ----------
    [Theory]
    [InlineData("UT-RUL-275 Đã đặt, cần cho chẩn đoán", true, "Ordered", true)]
    [InlineData("UT-RUL-276 Có kết quả nhưng chưa đọc", true, "ResultAvailable", true)]
    [InlineData("UT-RUL-277 Đã đọc", true, "Reviewed", false)]
    [InlineData("UT-RUL-278 Đã hủy", true, "Cancelled", false)]
    [InlineData("UT-RUL-279 Không bắt buộc cho chẩn đoán", false, "Ordered", false)]
    public void BlocksDiagnosis(string caseName, bool required, string state, bool expected) =>
        Assert.Equal(expected, InvestigationRules.BlocksDiagnosis(required, state));

    [Theory]
    [InlineData("UT-RUL-280 Hợp lệ", "XRay", "Phim quanh chóp", "Răng 16", "Đau", true)]
    [InlineData("UT-RUL-281 Loại lạ", "Ultrasound", "Siêu âm", null, "Đau", false)]
    [InlineData("UT-RUL-282 Thiếu tên", "Lab", " ", null, "Đau", false)]
    [InlineData("UT-RUL-283 Thiếu lý do", "Lab", "Công thức máu", null, "", false)]
    public void OrderValid(string caseName, string kind, string? name, string? region, string? reason, bool expected) =>
        Assert.Equal(expected, InvestigationRules.OrderValid(kind, name, region, reason));

    private static readonly string[] AllGrants = ["documents.upload", "investigations.results.receive", "examinations.manage"];

    [Theory]
    [InlineData("UT-RUL-284 Trợ lý, chỉ định mới", "Ordered", true, false, true, "upload,result")]
    [InlineData("UT-RUL-285 Bác sĩ của lượt, chỉ định mới", "Ordered", true, true, true, "upload,result,cancel")]
    [InlineData("UT-RUL-286 Bác sĩ của lượt, có kết quả", "ResultAvailable", true, true, true, "review,cancel")]
    [InlineData("UT-RUL-287 Bác sĩ khác", "ResultAvailable", true, false, false, "")]
    [InlineData("UT-RUL-288 Lượt đã đóng", "Ordered", false, true, true, "")]
    [InlineData("UT-RUL-289 Đã đọc", "Reviewed", true, true, true, "")]
    public void InvestigationActions(string caseName, string state, bool visitOpen, bool own, bool mayEnterResult, string expected) =>
        Assert.Equal(expected, string.Join(",", InvestigationRules.Actions(state, visitOpen, own, mayEnterResult, AllGrants)));

    [Fact]
    public void InvestigationActions_UT_RUL_290_follow_the_grants() =>
        Assert.Equal("result", string.Join(",", InvestigationRules.Actions("Ordered", true, true, true, ["investigations.results.receive"])));

    // ---------- ClinicalDocumentRules (tệp lâm sàng) ----------
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 0x00, 0xff, 0xd9];
    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n%%EOF");

    [Fact]
    public void FileProblem_UT_RUL_291_accepts_matching_type_extension_and_signature()
    {
        Assert.Null(ClinicalDocumentRules.FileProblem("phim.jpg", "image/jpeg", Jpeg));
        Assert.Null(ClinicalDocumentRules.FileProblem("PHIM.JPEG", "image/jpeg", Jpeg));
        Assert.Null(ClinicalDocumentRules.FileProblem("ketqua.pdf", "application/pdf", Pdf));
    }

    [Theory]
    [InlineData("UT-RUL-292 Đuôi không khớp MIME", "phim.png", "image/jpeg", ClinicalFileProblem.TypeMismatch)]
    [InlineData("UT-RUL-293 Nội dung không phải PDF", "phim.pdf", "application/pdf", ClinicalFileProblem.TypeMismatch)]
    [InlineData("UT-RUL-294 MIME không hỗ trợ", "phim.gif", "image/gif", ClinicalFileProblem.TypeMismatch)]
    [InlineData("UT-RUL-295 Tên có đường dẫn", "../phim.jpg", "image/jpeg", ClinicalFileProblem.EmptyTooLargeOrBadName)]
    public void FileProblem(string caseName, string fileName, string contentType, ClinicalFileProblem expected) =>
        Assert.Equal((ClinicalFileProblem?)expected, ClinicalDocumentRules.FileProblem(fileName, contentType, Jpeg));

    [Fact]
    public void FileProblem_UT_RUL_296_rejects_empty_and_oversized_files()
    {
        Assert.Equal((ClinicalFileProblem?)ClinicalFileProblem.EmptyTooLargeOrBadName, ClinicalDocumentRules.FileProblem("a.jpg", "image/jpeg", []));
        Assert.Equal((ClinicalFileProblem?)ClinicalFileProblem.EmptyTooLargeOrBadName,
            ClinicalDocumentRules.FileProblem("a.jpg", "image/jpeg", new byte[ClinicalDocumentRules.MaxBytes + 1]));
    }

    [Theory]
    [InlineData("UT-RUL-297 Lượt đang chờ", "Queued", true)]
    [InlineData("UT-RUL-298 Đã xác nhận khám", "ExaminationConfirmed", true)]
    [InlineData("UT-RUL-299 Đã xong lượt", "Completed", false)]
    [InlineData("UT-RUL-300 Đã hủy lượt", "Cancelled", false)]
    public void VisitAcceptsUpload(string caseName, string status, bool expected) =>
        Assert.Equal(expected, ClinicalDocumentRules.VisitAcceptsUpload(status));

    [Fact]
    public void AiAnalyzable_UT_RUL_301_only_xray_images() =>
        Assert.Equal((true, false, false), (ClinicalDocumentRules.AiAnalyzable("XRay", "image/png"),
            ClinicalDocumentRules.AiAnalyzable("XRay", "application/pdf"), ClinicalDocumentRules.AiAnalyzable("IntraoralPhoto", "image/jpeg")));

    // ---------- FamilyMemberRules ----------
    [Theory]
    [InlineData("UT-RUL-302 Số di động hợp lệ", "0912345678", true)]
    [InlineData("UT-RUL-303 Đầu số 02 (cố định)", "0212345678", false)]
    [InlineData("UT-RUL-304 Thiếu một chữ số", "091234567", false)]
    [InlineData("UT-RUL-305 Có dấu cách", "091 234 5678", false)]
    public void FamilyPhoneValid(string caseName, string phone, bool expected) =>
        Assert.Equal(expected, FamilyMemberRules.PhoneValid(phone));

    [Fact]
    public void FamilyMember_UT_RUL_306_name_gender_and_birth_date()
    {
        var today = new DateOnly(2030, 1, 10);
        Assert.True(FamilyMemberRules.FullNameValid(new string('a', FamilyMemberRules.FullNameMaxLength)));
        Assert.False(FamilyMemberRules.FullNameValid(""));
        Assert.False(FamilyMemberRules.FullNameValid(new string('a', FamilyMemberRules.FullNameMaxLength + 1)));
        Assert.True(FamilyMemberRules.GenderValid("FEMALE"));
        Assert.False(FamilyMemberRules.GenderValid("female"));
        Assert.True(FamilyMemberRules.BirthDateValid(null, today));
        Assert.True(FamilyMemberRules.BirthDateValid(today, today));
        Assert.False(FamilyMemberRules.BirthDateValid(today.AddDays(1), today));
    }

    // ---------- FamilyAccessStatuses / FamilyAccessRules ----------
    [Theory]
    [InlineData("UT-RUL-307 Đang chờ thì rút", "Pending", "Withdrawn")]
    [InlineData("UT-RUL-308 Đã cấp thì thu hồi", "Verified", "Revoked")]
    public void FamilyAccessEnded(string caseName, string status, string expected) =>
        Assert.Equal(expected, FamilyAccessStatuses.Ended(status));

    [Theory]
    [InlineData("UT-RUL-309 Quyền còn hạn", "Verified", 1, "Verified")]
    [InlineData("UT-RUL-310 Quyền hết hạn đúng lúc này", "Verified", 0, "Expired")]
    [InlineData("UT-RUL-311 Yêu cầu đang chờ không hết hạn", "Pending", -1, "Pending")]
    public void FamilyAccessShownStatus(string caseName, string status, int hoursLeft, string expected) =>
        Assert.Equal(expected, FamilyAccessRules.ShownStatus(status, Now.AddHours(hoursLeft), Now));

    [Fact]
    public void FamilyAccess_UT_RUL_312_scopes_expiry_and_sharing_basis()
    {
        Assert.True(FamilyAccessRules.ScopesValid(["Examinations", "Documents"]));
        Assert.False(FamilyAccessRules.ScopesValid([]));
        Assert.False(FamilyAccessRules.ScopesValid(["Billing"]));
        Assert.True(FamilyAccessRules.ExpiryValid(Now.AddDays(FamilyAccessRules.MaxGrantDays), Now));
        Assert.False(FamilyAccessRules.ExpiryValid(Now.AddDays(FamilyAccessRules.MaxGrantDays).AddSeconds(1), Now));
        Assert.False(FamilyAccessRules.ExpiryValid(Now, Now));
        Assert.True(FamilySharingBases.StaffMayRecord("LegalRepresentative"));
        Assert.False(FamilySharingBases.StaffMayRecord(FamilySharingBases.DefaultFamilyBooking));
    }

    private static (FamilyRecordAccess Request, FamilyMember Member) FamilyRequest(string? code = null, DateOnly? birth = null) =>
        (new FamilyRecordAccess { DeclaredFullName = "Nguyễn Văn Bé", DeclaredBirthDate = birth, DeclaredPatientCode = code },
         new FamilyMember { FullName = "Nguyễn Văn Bé", BirthDate = birth });

    [Fact]
    public void FamilyPatientMatches_UT_RUL_313_ignores_case_diacritics_and_code_case()
    {
        var (request, member) = FamilyRequest("bn-001", new DateOnly(2020, 5, 1));
        Assert.True(FamilyAccessRules.PatientMatches(request, member, "nguyen  van be", new DateOnly(2020, 5, 1), "BN-001"));
    }

    [Fact]
    public void FamilyPatientMatches_UT_RUL_314_declared_birth_date_must_match_even_when_patient_has_none()
    {
        var (request, member) = FamilyRequest(birth: new DateOnly(2020, 5, 1));
        Assert.False(FamilyAccessRules.PatientMatches(request, member, "Nguyễn Văn Bé", null, "BN-001"));
        var (undated, undatedMember) = FamilyRequest();
        Assert.True(FamilyAccessRules.PatientMatches(undated, undatedMember, "Nguyễn Văn Bé", new DateOnly(2020, 5, 1), "BN-001"));
    }

    [Fact]
    public void FamilyPatientMatches_UT_RUL_315_relative_edited_after_request_does_not_match()
    {
        var (request, member) = FamilyRequest();
        member.FullName = "Nguyễn Văn Bê";
        Assert.False(FamilyAccessRules.PatientMatches(request, member, "Nguyễn Văn Bé", null, "BN-001"));
    }

    [Fact]
    public void FamilyDefaultGrant_UT_RUL_316_only_over_pending_history_and_matching_request()
    {
        Assert.True(FamilyAccessRules.DefaultGrantAllowed([]));
        Assert.True(FamilyAccessRules.DefaultGrantAllowed([new FamilyRecordAccess()]));
        Assert.False(FamilyAccessRules.DefaultGrantAllowed([new FamilyRecordAccess(), new FamilyRecordAccess { Status = FamilyAccessStatuses.Rejected }]));
        var (request, member) = FamilyRequest("BN-001");
        Assert.True(FamilyAccessRules.PendingFits(request, member, "bn-001"));
        Assert.False(FamilyAccessRules.PendingFits(request, member, "BN-002"));
    }

    [Fact]
    public void FamilyDefaultGrant_UT_RUL_317_grants_every_scope_for_a_year()
    {
        var row = new FamilyRecordAccess();
        FamilyAccessRules.GrantDefault(row, 7, 2, 99, Now);
        Assert.Equal((FamilyAccessStatuses.Verified, 7, 2, 99, Now.AddDays(365), "DefaultFamilyBooking"),
            (row.Status, row.PatientId!.Value, row.BranchId!.Value, row.DecidedBy!.Value, row.ExpiresAt!.Value, row.SharingBasis));
        Assert.Equal(FamilyRecordScopes.All, row.Scopes);
        Assert.NotSame(FamilyRecordScopes.All, row.Scopes);
    }

    // ---------- PatientLinkRules ----------
    [Theory]
    [InlineData("UT-RUL-318 Bỏ dấu, chữ đ và khoảng trắng thừa", "  Đặng   thị Hồng ", "DANG THI HONG")]
    [InlineData("UT-RUL-319 Đã chuẩn hóa thì giữ nguyên", "LE MINH", "LE MINH")]
    public void NormalizeName(string caseName, string value, string expected) =>
        Assert.Equal(expected, PatientLinkRules.NormalizeName(value));

    [Theory]
    [InlineData("UT-RUL-320 Chưa có yêu cầu", null, "NOT_LINKED", true)]
    [InlineData("UT-RUL-321 Chỉ có yêu cầu đã rút", "WITHDRAWN", "NOT_LINKED", true)]
    [InlineData("UT-RUL-322 Đang chờ duyệt", "PENDING", "PENDING", false)]
    [InlineData("UT-RUL-323 Đã liên kết", "VERIFIED", "VERIFIED", false)]
    [InlineData("UT-RUL-324 Bị từ chối thì gửi lại được", "REJECTED", "REJECTED", true)]
    public void LinkOverview(string caseName, string? current, string expectedStatus, bool canSubmit)
    {
        var status = PatientLinkRules.OverviewStatus(current);
        Assert.Equal((expectedStatus, canSubmit), (status, PatientLinkRules.CanSubmit(status)));
    }

    [Fact]
    public void Link_UT_RUL_325_birth_date_code_and_filter()
    {
        var today = new DateOnly(2030, 1, 10);
        Assert.True(PatientLinkRules.BirthDateValid(new DateOnly(1900, 1, 1), today));
        Assert.False(PatientLinkRules.BirthDateValid(new DateOnly(1899, 12, 31), today));
        Assert.False(PatientLinkRules.BirthDateValid(today.AddDays(1), today));
        Assert.True(PatientLinkRules.PatientCodeValid("BN-0001_a"));
        Assert.False(PatientLinkRules.PatientCodeValid("BN 0001"));
        Assert.True(PatientLinkRules.FilterValid("ALL"));
        Assert.True(PatientLinkRules.FilterValid("REVOKED"));
        Assert.False(PatientLinkRules.FilterValid("NOT_LINKED"));
    }

    [Fact]
    public void Link_UT_RUL_326_decision_time_and_public_note_follow_status()
    {
        var link = new PatientAccountLink { ReviewedAt = Now, RevokedAt = Now.AddDays(1), WithdrawnAt = Now.AddDays(2) };
        link.Status = PatientLinkStatus.Revoked;
        Assert.Equal(Now.AddDays(1), PatientLinkRules.DecidedAt(link));
        link.Status = PatientLinkStatus.Withdrawn;
        Assert.Equal(Now.AddDays(2), PatientLinkRules.DecidedAt(link));
        link.Status = PatientLinkStatus.Rejected;
        Assert.Equal(Now, PatientLinkRules.DecidedAt(link));
        Assert.Equal((true, false), (PatientLinkRules.PublicNoteShown(PatientLinkStatus.Rejected), PatientLinkRules.PublicNoteShown(PatientLinkStatus.Withdrawn)));
    }

    [Theory]
    [InlineData("UT-RUL-327 Khớp tên bỏ dấu, không khai ngày sinh", null, null, true)]
    [InlineData("UT-RUL-328 Hồ sơ chưa có ngày sinh thì bỏ qua", "1990-05-12", null, true)]
    [InlineData("UT-RUL-329 Ngày sinh khác nhau", "1990-05-12", "1990-05-13", false)]
    public void LinkIdentityMatches(string caseName, string? declaredBirth, string? patientBirth, bool expected)
    {
        var link = new PatientAccountLink { DeclaredFullName = "nguyen van an",
            DeclaredBirthDate = declaredBirth == null ? null : DateOnly.Parse(declaredBirth) };
        Assert.Equal(expected, PatientLinkRules.IdentityMatches(link, "Nguyễn Văn An",
            patientBirth == null ? null : DateOnly.Parse(patientBirth), "BN-DEMO-0001"));
    }

    [Fact]
    public void LinkIdentityMatches_UT_RUL_330_declared_code_compared_ignoring_case()
    {
        var link = new PatientAccountLink { DeclaredFullName = "Nguyễn Văn An", DeclaredPatientCode = "bn-demo-0001" };
        Assert.True(PatientLinkRules.IdentityMatches(link, "Nguyễn Văn An", null, "BN-DEMO-0001"));
        Assert.False(PatientLinkRules.IdentityMatches(link, "Nguyễn Văn An", null, "BN-DEMO-0002"));
    }

    // ---------- PrescriptionRules ----------
    [Theory]
    [InlineData("UT-RUL-331 Đơn không có thuốc", 0, false)]
    [InlineData("UT-RUL-332 Một thuốc", 1, true)]
    [InlineData("UT-RUL-333 Đúng 30 thuốc (biên)", 30, true)]
    [InlineData("UT-RUL-334 31 thuốc", 31, false)]
    public void PrescriptionItemCount(string caseName, int count, bool expected) =>
        Assert.Equal(expected, PrescriptionRules.ItemCountValid(count));

    [Theory]
    [InlineData("UT-RUL-335 Dòng thuốc hợp lệ", 1, null, "viên", true)]
    [InlineData("UT-RUL-336 Số lượng 0", 0, null, "viên", false)]
    [InlineData("UT-RUL-337 Số lượng 10000 (biên)", 10000, null, "viên", true)]
    [InlineData("UT-RUL-338 Số lượng 10001", 10001, null, "viên", false)]
    [InlineData("UT-RUL-339 Thiếu đơn vị", 5, null, "  ", false)]
    [InlineData("UT-RUL-340 Đơn vị 40 ký tự có khoảng trắng hai đầu", 5, null, " 0123456789012345678901234567890123456789 ", true)]
    public void PrescriptionItemValid(string caseName, int quantity, string? instructions, string? unit, bool expected) =>
        Assert.Equal(expected, PrescriptionRules.ItemValid(Guid.NewGuid(), quantity, instructions, unit));

    [Fact]
    public void PrescriptionItem_UT_RUL_341_needs_medicine_and_short_instructions()
    {
        Assert.False(PrescriptionRules.ItemValid(Guid.Empty, 1, null, "viên"));
        Assert.True(PrescriptionRules.ItemValid(Guid.NewGuid(), 1, new string('a', 1000), "viên"));
        Assert.False(PrescriptionRules.ItemValid(Guid.NewGuid(), 1, new string('a', 1001), "viên"));
    }

    [Fact]
    public void Prescription_UT_RUL_342_texts_and_date()
    {
        var today = new DateOnly(2030, 1, 10);
        Assert.True(PrescriptionRules.TextsValid(null, null, new string('a', 4000)));
        Assert.False(PrescriptionRules.TextsValid(null, new string('a', 1001), null));
        Assert.True(PrescriptionRules.PrescribedOnValid(today, today));
        Assert.False(PrescriptionRules.PrescribedOnValid(today.AddDays(1), today));
        Assert.True(PrescriptionRules.PrescribedOnValid(new DateOnly(2000, 1, 1), today));
        Assert.False(PrescriptionRules.PrescribedOnValid(new DateOnly(1999, 12, 31), today));
    }

    [Theory]
    [InlineData("UT-RUL-343 Chỉ chẩn đoán chọn", "Viêm lợi", null, "Viêm lợi")]
    [InlineData("UT-RUL-344 Chỉ chẩn đoán khác", "", "Đau sau nhổ răng", "Đau sau nhổ răng")]
    [InlineData("UT-RUL-345 Cả hai thì nối bằng dấu chấm phẩy", "Viêm lợi", "Sâu răng 36", "Viêm lợi; Sâu răng 36")]
    public void PrescriptionShownDiagnosis(string caseName, string diagnosis, string? other, string expected) =>
        Assert.Equal(expected, PrescriptionRules.ShownDiagnosis(diagnosis, other));

    // ---------- PatientRules ----------
    [Theory]
    [InlineData("UT-RUL-346 Số có khoảng trắng và dấu chấm", "090 123.4567", true, "0901234567")]
    [InlineData("UT-RUL-347 Số quốc tế có dấu +", "+84 90-123-4567", true, "+84901234567")]
    [InlineData("UT-RUL-348 Chỉ 7 chữ số", "0901234", false, "0901234")]
    [InlineData("UT-RUL-349 Có chữ cái", "0901abc567", false, "0901567")]
    [InlineData("UT-RUL-350 Dấu + ở giữa", "090+1234567", false, "0901234567")]
    public void PatientPhone(string caseName, string phone, bool valid, string normalized) =>
        Assert.Equal((valid, normalized), (PatientRules.PhoneValid(phone), PatientRules.NormalizePhone(phone)));

    [Fact]
    public void Patient_UT_RUL_351_dates_and_code()
    {
        var today = new DateOnly(2030, 1, 10);
        Assert.True(PatientRules.DateValid(null, today));
        Assert.True(PatientRules.DateValid(new DateOnly(1900, 1, 1), today));
        Assert.False(PatientRules.DateValid(new DateOnly(1899, 12, 31), today));
        Assert.False(PatientRules.DateValid(today.AddDays(1), today));
        Assert.True(PatientRules.CodeValid("BN-000123"));
        Assert.False(PatientRules.CodeValid("-BN1"));
        Assert.False(PatientRules.CodeValid("bn1"));
        Assert.Null(PatientRules.NormalizePhone(" - "));
    }

    [Theory]
    [InlineData("UT-RUL-352 Không khai người giám hộ", null, null, null, null)]
    [InlineData("UT-RUL-353 Có quan hệ mà thiếu tên", null, "Mẹ", null, GuardianGap.Name)]
    [InlineData("UT-RUL-354 Có SĐT mà thiếu tên", null, null, "0901234567", GuardianGap.Name)]
    [InlineData("UT-RUL-355 Có tên mà thiếu quan hệ", "Trần Thị Mai", null, null, GuardianGap.Relationship)]
    [InlineData("UT-RUL-356 Đủ tên và quan hệ", "Trần Thị Mai", "Mẹ", null, null)]
    public void PatientGuardian(string caseName, string? name, string? relationship, string? phone, GuardianGap? expected) =>
        Assert.Equal(expected, PatientRules.GuardianGapOf(name, relationship, phone));

    [Fact]
    public void PatientDuplicates_UT_RUL_357_reasons_given_name_and_missing_inputs()
    {
        var birth = new DateOnly(1990, 5, 12);
        Assert.Equal("AN", PatientRules.GivenName("NGUYEN VAN AN"));
        Assert.Equal(new[] { DuplicateMatch.Name, DuplicateMatch.Phone, DuplicateMatch.BirthDate },
            PatientRules.DuplicateMatches("NGUYEN VAN AN", "0901234567", birth, "NGUYEN VAN AN", "0901234567", birth).ToArray());
        Assert.Equal(new[] { DuplicateMatch.BirthDate }, PatientRules.DuplicateMatches("LE VAN AN", null, birth, "NGUYEN VAN AN", null, birth).ToArray());
        Assert.Empty(PatientRules.DuplicateMatches("LE VAN AN", null, null, "NGUYEN VAN AN", null, null));
    }

    // ---------- ReceptionRules ----------
    [Theory]
    [InlineData("UT-RUL-358 Tham số hợp lệ", 2030, 1, 20, null, null, true)]
    [InlineData("UT-RUL-359 Cỡ trang ngoài 20/50/100", 2030, 1, 30, null, null, false)]
    [InlineData("UT-RUL-360 Trang 0", 2030, 0, 20, null, null, false)]
    [InlineData("UT-RUL-361 Năm 1999", 1999, 1, 20, null, null, false)]
    [InlineData("UT-RUL-362 Mã bác sĩ 0", 2030, 1, 50, null, 0, false)]
    [InlineData("UT-RUL-363 Từ khóa 101 ký tự", 2030, 1, 100, "x", null, false)]
    public void ReceptionQuery(string caseName, int year, int page, int pageSize, string? keyword, int? dentistId, bool expected) =>
        Assert.Equal(expected, ReceptionRules.QueryValid(new DateOnly(year, 1, 10), page, pageSize,
            keyword == null ? null : new string('x', ReceptionRules.KeywordMaxLength + 1), dentistId));

    [Theory]
    [InlineData("UT-RUL-364 Tên khác dấu/hoa thường, lịch không có ngày sinh", "nguyen van an", null, "1990-05-12", true)]
    [InlineData("UT-RUL-365 Ngày sinh khớp", "Nguyễn Văn An", "1990-05-12", "1990-05-12", true)]
    [InlineData("UT-RUL-366 Ngày sinh khác", "Nguyễn Văn An", "1990-05-12", "1990-05-13", false)]
    [InlineData("UT-RUL-367 Lịch có ngày sinh, hồ sơ không có", "Nguyễn Văn An", "1990-05-12", null, false)]
    [InlineData("UT-RUL-368 Chỉ khác dấu", "Nguyễn Văn Ân", null, null, true)]
    [InlineData("UT-RUL-369 Khác hẳn tên", "Nguyễn Văn Bình", null, null, false)]
    public void ReceptionAttendee(string caseName, string attendee, string? attendeeBirth, string? patientBirth, bool expected) =>
        Assert.Equal(expected, ReceptionRules.AttendeeMatches(attendee, attendeeBirth == null ? null : DateOnly.Parse(attendeeBirth),
            "Nguyễn Văn An", patientBirth == null ? null : DateOnly.Parse(patientBirth)));

    [Fact]
    public void Reception_UT_RUL_370_arrival_time_and_wait()
    {
        // Now is 09:00 in the clinic (02:00 UTC); clinic midnight is 17:00 UTC of the previous day.
        Assert.True(ReceptionRules.ArrivalValid(Now, Now));
        Assert.True(ReceptionRules.ArrivalValid(new DateTimeOffset(2030, 1, 9, 17, 0, 0, TimeSpan.Zero), Now));
        Assert.False(ReceptionRules.ArrivalValid(new DateTimeOffset(2030, 1, 9, 16, 59, 0, TimeSpan.Zero), Now));
        Assert.False(ReceptionRules.ArrivalValid(Now.AddMinutes(1), Now));
        Assert.Equal(25, ReceptionRules.WaitMinutes("Queued", Now.AddMinutes(-25.9), Now));
        Assert.Equal(0, ReceptionRules.WaitMinutes("Queued", Now.AddMinutes(5), Now));
        Assert.Equal(0, ReceptionRules.WaitMinutes("InProgress", Now.AddMinutes(-25), Now));
    }

    // ---------- ScheduleRules ----------
    [Theory]
    [InlineData("UT-RUL-371 Thứ hai là đầu tuần", "2030-01-07", "2030-01-07", 0)]
    [InlineData("UT-RUL-372 Thứ năm", "2030-01-10", "2030-01-07", 3)]
    [InlineData("UT-RUL-373 Chủ nhật thuộc tuần trước đó", "2030-01-13", "2030-01-07", 6)]
    public void ScheduleWeekStart(string caseName, string date, string monday, int day)
    {
        var d = DateOnly.Parse(date);
        Assert.Equal((DateOnly.Parse(monday), day), (ScheduleRules.WeekStart(d), ScheduleRules.DayIndex(d)));
    }

    [Fact]
    public void Schedule_UT_RUL_374_first_weekday_on_or_after_and_clinic_moment()
    {
        var thursday = new DateOnly(2030, 1, 10);
        Assert.Equal(thursday, ScheduleRules.FirstOnOrAfter(thursday, 3));
        Assert.Equal(new DateOnly(2030, 1, 14), ScheduleRules.FirstOnOrAfter(thursday, 0));
        Assert.Equal(new DateOnly(2030, 1, 13), ScheduleRules.FirstOnOrAfter(thursday, 6));
        var moment = ScheduleRules.ClinicMoment(thursday, 9 * 60 + 30);
        Assert.Equal((TimeSpan.FromHours(7), 9, 30), (moment.Offset, moment.Hour, moment.Minute));
        Assert.Equal(new DateTimeOffset(2030, 1, 10, 2, 30, 0, TimeSpan.Zero), moment);
        Assert.True(ScheduleRules.DateInRange(new DateOnly(2100, 12, 31)));
        Assert.False(ScheduleRules.DateInRange(new DateOnly(1999, 12, 31)));
    }

    private static readonly SchedulePeriod[] Shift = [new(3, 480, 600, "Work"), new(3, 780, 840, "Work"), new(4, 480, 600, "Work")];

    [Fact]
    public void Schedule_UT_RUL_375_candidate_minutes_follow_slot_step_inside_each_shift()
    {
        Assert.Equal(new[] { 480, 510, 540, 570, 780, 810 }, ScheduleRules.CandidateMinutes(Shift, 3, 30, 30).ToArray());
        // A 50-minute step still offers the shift start and every later step that begins inside the shift.
        Assert.Equal(new[] { 480, 530, 580, 780, 830 }, ScheduleRules.CandidateMinutes(Shift, 3, 50, 30).ToArray());
        Assert.Equal(new[] { 1410 }, ScheduleRules.CandidateMinutes([new(0, 1410, 1440, "Work")], 0, 15, 30).ToArray());
        Assert.Empty(ScheduleRules.CandidateMinutes([new(0, 1410, 1440, "Work")], 0, 15, 45));
    }

    [Theory]
    [InlineData("UT-RUL-376 Đúng mốc slot trong ca", 510, 30, true)]
    [InlineData("UT-RUL-377 Lệch mốc slot", 495, 30, false)]
    [InlineData("UT-RUL-378 Ngoài ca", 700, 30, false)]
    [InlineData("UT-RUL-379 Bắt đầu đúng giờ hết ca", 600, 30, false)]
    public void ScheduleOnSlotGrid(string caseName, int minute, int slot, bool expected) =>
        Assert.Equal(expected, ScheduleRules.OnSlotGrid(Shift, 3, minute, 30, slot));

    [Fact]
    public void Schedule_UT_RUL_380_exception_wins_then_latest_template()
    {
        var day = new DateOnly(2030, 1, 10);
        WorkingScheduleRevision Rev(string kind, DateOnly date, int version) => new() { Kind = kind, Date = date, Version = version };
        var oldTemplate = Rev("Template", day.AddDays(-30), 1);
        var newTemplate = Rev("Template", day.AddDays(-7), 2);
        var future = Rev("Template", day.AddDays(1), 5);
        var exception = Rev("Exception", day, 3);
        var laterException = Rev("Exception", day, 4);
        Assert.Same(newTemplate, ScheduleRules.Effective([oldTemplate, newTemplate, future], day));
        Assert.Same(laterException, ScheduleRules.Effective([oldTemplate, exception, laterException, newTemplate], day));
        Assert.Same(newTemplate, ScheduleRules.Effective([newTemplate, exception], day.AddDays(-1)));
        Assert.Null(ScheduleRules.Effective([future], day));
    }

    [Fact]
    public void Schedule_UT_RUL_381_work_mask_and_capacity_runs()
    {
        var mask = ScheduleRules.WorkMask([("Work", 480, 600), ("Break", 540, 560), ("Work", 1430, 1500)]);
        Assert.Equal((true, false, true, false, true), (mask[480], mask[545], mask[560], mask[600], mask[1439]));
        var doctors = new int[ScheduleRules.MinutesPerDay];
        for (var m = 480; m < 540; m++) doctors[m] = 3;
        for (var m = 540; m < 600; m++) doctors[m] = 4;
        for (var m = 600; m < 660; m++) doctors[m] = 2;
        Assert.Equal(new[] { new CapacityRun(480, 540, 3), new CapacityRun(540, 600, 4) }, ScheduleRules.OverCapacityRuns(doctors, 2).ToArray());
        doctors[1439] = 5;
        Assert.Equal(new CapacityRun(1439, 1440, 5), ScheduleRules.OverCapacityRuns(doctors, 2)[^1]);
    }

    [Theory]
    [InlineData("UT-RUL-382 Lịch mẫu hợp lệ", "Template", "", 0, 480, 720, 1, true)]
    [InlineData("UT-RUL-383 Lịch có hiệu lực từ hôm qua", "Template", "", -1, 480, 720, 1, false)]
    [InlineData("UT-RUL-384 Không đúng mốc 30 phút", "Template", "", 0, 480, 705, 1, false)]
    [InlineData("UT-RUL-385 Ngoại lệ thiếu lý do", "Exception", " ", 0, 480, 720, 1, false)]
    [InlineData("UT-RUL-386 Ngoại lệ đặt khác thứ", "Exception", "Nghỉ phép", 0, 480, 720, 2, false)]
    [InlineData("UT-RUL-387 Ngoại lệ đúng thứ", "Exception", "Đổi ca", 0, 480, 720, 3, true)]
    [InlineData("UT-RUL-388 Loại lịch lạ", "Weekly", "", 0, 480, 720, 1, false)]
    public void ScheduleRecurringValid(string caseName, string kind, string reason, int daysFromToday, int start, int end, int day, bool expected)
    {
        var today = new DateOnly(2030, 1, 10); // Thursday: weekday index 3.
        Assert.Equal(expected, ScheduleRules.RecurringValid(today.AddDays(daysFromToday), today, kind, reason,
            [new BranchSchedulePeriod(1, day, start, end, "Work")]));
    }

    [Fact]
    public void ScheduleRecurring_UT_RUL_389_one_branch_per_day()
    {
        var today = new DateOnly(2030, 1, 10);
        Assert.False(ScheduleRules.RecurringValid(today, today, "Template", "",
            [new BranchSchedulePeriod(1, 1, 480, 600, "Work"), new BranchSchedulePeriod(2, 1, 780, 900, "Work")]));
        Assert.True(ScheduleRules.RecurringValid(today, today, "Template", "",
            [new BranchSchedulePeriod(1, 1, 480, 600, "Work"), new BranchSchedulePeriod(2, 2, 780, 900, "Work")]));
    }

    [Fact]
    public void BookingSettings_UT_RUL_390_slot_step_and_service()
    {
        Assert.Equal((true, true, false, false), (BookingSettingsRules.SlotIntervalValid(1), BookingSettingsRules.SlotIntervalValid(120),
            BookingSettingsRules.SlotIntervalValid(0), BookingSettingsRules.SlotIntervalValid(121)));
        Assert.True(BookingSettingsRules.ServiceValid(0, " Cạo vôi ", 30));
        Assert.False(BookingSettingsRules.ServiceValid(-1, "Cạo vôi", 30));
        Assert.False(BookingSettingsRules.ServiceValid(0, " ", 30));
        Assert.False(BookingSettingsRules.ServiceValid(0, new string('a', 161), 30));
        Assert.False(BookingSettingsRules.ServiceValid(0, "Cạo vôi", 481));
    }

    // ---------- PhoneNumbers / SystemSettings rules ----------
    [Theory]
    [InlineData("UT-RUL-391 Số 10 chữ số", "0901234567", true)]
    [InlineData("UT-RUL-392 Chỉ dấu gạch (không có chữ số)", "-", false)]
    [InlineData("UT-RUL-393 Có ngoặc và dấu +", "+84 (28) 3822 1234", true)]
    [InlineData("UT-RUL-394 Có chữ cái", "0901 abc 567", false)]
    public void PhoneNumberValid(string caseName, string phone, bool expected)
    {
        Assert.Equal(expected, PhoneNumbers.Valid(phone));
        Assert.Equal(expected, PatientRules.PhoneValid(phone));
        Assert.Equal(expected, CatalogRules.PhoneValid(phone));
    }

    [Theory]
    [InlineData("UT-RUL-395 Trang 1, cỡ 20", 1, 20, null, true)]
    [InlineData("UT-RUL-396 Cỡ trang 25", 1, 25, null, false)]
    [InlineData("UT-RUL-397 Trang 0", 0, 50, null, false)]
    [InlineData("UT-RUL-398 Trang tràn số nguyên", int.MaxValue, 100, null, false)]
    [InlineData("UT-RUL-399 Từ khóa 161 ký tự", 1, 100, 161, false)]
    [InlineData("UT-RUL-400 Từ khóa 160 ký tự", 1, 100, 160, true)]
    public void CatalogListQuery(string caseName, int page, int pageSize, int? searchLength, bool expected) =>
        Assert.Equal(expected, CatalogRules.ListQueryValid(page, pageSize, searchLength == null ? null : new string('a', searchLength.Value)));

    [Theory]
    [InlineData("UT-RUL-401 Mã danh mục hợp lệ", "VT-01.A_2", true)]
    [InlineData("UT-RUL-402 Mã chữ thường", "vt01", false)]
    [InlineData("UT-RUL-403 Mã bắt đầu bằng dấu gạch", "-VT", false)]
    public void CatalogCode(string caseName, string code, bool expected) => Assert.Equal(expected, CatalogRules.CodeValid(code));

    [Fact]
    public void Branch_UT_RUL_404_code_and_phone()
    {
        Assert.True(BranchRules.CodeValid("cn_quan-1"));
        Assert.False(BranchRules.CodeValid("CN 1"));
        Assert.False(BranchRules.CodeValid(new string('A', 41)));
        Assert.True(BranchRules.PhoneValid("(028) 3822.1234"));
        Assert.False(BranchRules.PhoneValid("028-abc"));
        Assert.False(BranchRules.PhoneValid(new string('1', 21)));
    }

    [Fact]
    public void PatientCodePolicy_UT_RUL_405_prefix_and_generated_code()
    {
        Assert.True(PatientCodePolicyRules.PrefixValid(""));
        Assert.True(PatientCodePolicyRules.PrefixValid("BN-HCM"));
        Assert.False(PatientCodePolicyRules.PrefixValid("bn"));
        Assert.False(PatientCodePolicyRules.PrefixValid(new string('A', 13)));
        Assert.Equal("BN000042", PatientCodePolicyRules.CodeFor("BN", 42));
        Assert.Equal("BN1234567", PatientCodePolicyRules.CodeFor("BN", 1234567));
        Assert.Contains(30, PatientCodePolicyRules.IdleTimeoutChoices);
        Assert.DoesNotContain(15, PatientCodePolicyRules.IdleTimeoutChoices);
    }

    [Theory]
    [InlineData("UT-RUL-406 Mật khẩu", "smtpPassword", true)]
    [InlineData("UT-RUL-407 Tài khoản ngân hàng", "BankAccount", true)]
    [InlineData("UT-RUL-408 Trường thường", "displayName", false)]
    public void SettingsAuditSecret(string caseName, string field, bool expected) => Assert.Equal(expected, SettingsAuditRules.IsSecret(field));

    // ---------- FinanceStatisticsRules ----------
    [Fact]
    public void FinanceStatistics_UT_RUL_409_query_and_period()
    {
        var day = new DateOnly(2030, 1, 10);
        Assert.True(FinanceStatisticsRules.QueryValid(null, null, null));
        Assert.True(FinanceStatisticsRules.QueryValid(day, day, 1));
        Assert.False(FinanceStatisticsRules.QueryValid(day, day.AddDays(-1), null));
        Assert.False(FinanceStatisticsRules.QueryValid(null, null, 0));
        Assert.True(FinanceStatisticsRules.InPeriod(day, null, null));
        Assert.True(FinanceStatisticsRules.InPeriod(day, day, day));
        Assert.False(FinanceStatisticsRules.InPeriod(day, day.AddDays(1), null));
        Assert.False(FinanceStatisticsRules.InPeriod(day, null, day.AddDays(-1)));
    }

    [Theory]
    [InlineData("UT-RUL-410 Trả thiếu", 300, 1000, 300)]
    [InlineData("UT-RUL-411 Trả dư bị chặn ở giá", 1500, 1000, 1000)]
    [InlineData("UT-RUL-412 Số âm tính là 0", -50, 1000, 0)]
    public void FinanceStatisticsPaidWithin(string caseName, long paid, long cost, long expected) =>
        Assert.Equal(expected, FinanceStatisticsRules.PaidWithin(paid, cost));

    [Theory]
    [InlineData("UT-RUL-413 Hồ sơ mở còn nợ", "Open", 1000, 400, 1000, 600)]
    [InlineData("UT-RUL-414 Hồ sơ mở trả dư", "Open", 1000, 1200, 1000, 0)]
    [InlineData("UT-RUL-415 Hồ sơ hủy chỉ giữ phần đã trả", "Cancelled", 1000, 400, 400, 0)]
    [InlineData("UT-RUL-416 Hồ sơ hủy trả dư", "Cancelled", 1000, 1200, 1000, 0)]
    public void FinanceStatisticsTotals(string caseName, string state, long billed, long paid, long expectedBilled, long expectedDue) =>
        Assert.Equal((expectedBilled, expectedDue), FinanceStatisticsRules.Totals(state, billed, paid));

    [Theory]
    [InlineData("UT-RUL-417 Chỉ có cọc chưa dùng", "Open", 0, 0, 0, 500, 500, true)]
    [InlineData("UT-RUL-418 Đã có dịch vụ", "Open", 100, 0, 0, 500, 500, false)]
    [InlineData("UT-RUL-419 Cọc đã phân bổ", "Open", 0, 0, 200, 500, 500, false)]
    [InlineData("UT-RUL-420 Có tiền thanh toán ngoài cọc", "Open", 0, 0, 0, 700, 500, false)]
    [InlineData("UT-RUL-421 Hồ sơ đã hoàn tất", "Completed", 0, 0, 0, 500, 500, false)]
    [InlineData("UT-RUL-422 Không có cọc", "Open", 0, 0, 0, 0, 0, false)]
    public void FinanceStatisticsForfeit(string caseName, string state, long posted, long lab, long allocated, long received, long advance, bool expected) =>
        Assert.Equal(expected, FinanceStatisticsRules.CanForfeitDeposit(state, posted, lab, allocated, received, advance));

    // ---------- PaymentRules: deposit balance and the patient's record ----------
    [Theory]
    [InlineData("UT-RUL-423 Cọc nhận trừ phần lấy cho labo", PaymentKinds.AdvanceReceived, 1000, 300, 700)]
    [InlineData("UT-RUL-424 Cọc áp dụng làm giảm số dư", PaymentKinds.AdvanceApplied, 400, 0, -400)]
    [InlineData("UT-RUL-425 Thanh toán điều trị không đổi số dư cọc", PaymentKinds.TreatmentPayment, 500, 0, 0)]
    [InlineData("UT-RUL-426 Cọc bị giữ không đổi số dư cọc", PaymentKinds.AdvanceForfeited, 500, 0, 0)]
    public void AdvanceBalanceChange(string caseName, string kind, long amount, long labShare, long expected) =>
        Assert.Equal(expected, PaymentRules.AdvanceBalanceChangeVnd(kind, amount, labShare));

    [Theory]
    [InlineData("UT-RUL-427 Cùng bệnh nhân và chi nhánh", 1, 2, PaymentSources.App, true)]
    [InlineData("UT-RUL-428 Khác chi nhánh", 1, 3, PaymentSources.App, false)]
    [InlineData("UT-RUL-429 Dữ liệu cũ không xét chi nhánh", 1, 3, PaymentSources.Legacy, true)]
    [InlineData("UT-RUL-430 Khác bệnh nhân", 9, 2, PaymentSources.Legacy, false)]
    public void ShownOnPatientRecord(string caseName, int patientId, int branchId, string source, bool expected) =>
        Assert.Equal(expected, PaymentRules.ShownOnPatientRecord(patientId, branchId, source, 1, 2));

    [Theory]
    [InlineData("UT-RUL-431 Thanh toán điều trị", PaymentKinds.TreatmentPayment, PaymentSources.App, null, "TreatmentPayment")]
    [InlineData("UT-RUL-432 Tiền cọc", PaymentKinds.AdvanceReceived, PaymentSources.App, null, "Advance")]
    [InlineData("UT-RUL-433 Phiếu thu cũ", PaymentKinds.TreatmentPayment, PaymentSources.Legacy, "PAYMENT_RECEIPT", "PaymentReceipt")]
    [InlineData("UT-RUL-434 Thanh toán hồ sơ cũ", PaymentKinds.AdvanceReceived, PaymentSources.Legacy, "DOSSIER_PAYMENT", "DossierPayment")]
    public void PatientRecordKind(string caseName, string kind, string source, string? legacyTable, string expected) =>
        Assert.Equal(expected, PaymentRules.PatientRecordKind(kind, source, legacyTable));

    // ---------- RecoveryContactFormat ----------
    [Theory]
    [InlineData("UT-RUL-435 Email", " An.Nguyen@Example.com ", RecoveryChannel.Email, "an.nguyen@example.com")]
    [InlineData("UT-RUL-436 Số điện thoại", "+84 912-345-678", RecoveryChannel.Phone, "+84 912-345-678")]
    [InlineData("UT-RUL-437 Số quá ngắn", "12345", RecoveryChannel.Unknown, "12345")]
    [InlineData("UT-RUL-438 Rỗng", "  ", RecoveryChannel.Unknown, "")]
    [InlineData("UT-RUL-439 Email thiếu tên miền", "an@example", RecoveryChannel.Unknown, "an@example")]
    public void RecoveryContact(string caseName, string contact, RecoveryChannel channel, string normalized)
    {
        Assert.Equal(channel, RecoveryContactFormat.DetectChannel(contact));
        Assert.Equal(normalized, RecoveryContactFormat.Normalize(contact));
    }
}
