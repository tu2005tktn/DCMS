using System.Net;
using System.Text;
using System.Text.Json;
using DCMS.Application.Features.Finance;
using DCMS.Domain.Features.Finance;
using DCMS.Infrastructure.Features.Finance;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DCMS.UnitTests;

// Electronic invoice rules and the SePay gateway (docs/specs/E-INVOICE-SEPAY.vi.md). No network: SePay is stubbed.
public sealed class EInvoiceTests
{
    private static readonly DateTimeOffset Requested = new(2026, 12, 11, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reference_code_is_unique_per_attempt()
    {
        var payment = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        Assert.Equal("DCMS-0f8fad5bd9cb469fa16570867728950e", EInvoiceRules.ReferenceCode(payment, 1));
        Assert.Equal("DCMS-0f8fad5bd9cb469fa16570867728950e-2", EInvoiceRules.ReferenceCode(payment, 2));
    }

    [Theory]
    [InlineData(PaymentKinds.TreatmentPayment, 500_000, 500_000, 500_000)]
    // A deposit is invoiced only for its share auto-applied to lab fees (thu trước để làm labo).
    [InlineData(PaymentKinds.AdvanceReceived, 1_000_000, 300_000, 300_000)]
    [InlineData(PaymentKinds.AdvanceReceived, 1_000_000, 0, 0)]
    // A deposit used for services is invoiced then, in full.
    [InlineData(PaymentKinds.AdvanceApplied, 700_000, 700_000, 700_000)]
    // A forfeited deposit is other income: no invoice.
    [InlineData(PaymentKinds.AdvanceForfeited, 700_000, 0, 0)]
    public void Only_money_for_services_and_lab_fees_is_invoiced(string kind, long amount, long allocated, long expected) =>
        Assert.Equal(expected, EInvoiceRules.InvoiceableVnd(kind, amount, allocated));

    [Theory]
    [InlineData(PaymentKinds.TreatmentPayment, PaymentMethods.Cash, "TM")]
    [InlineData(PaymentKinds.TreatmentPayment, PaymentMethods.Transfer, "CK")]
    [InlineData(PaymentKinds.AdvanceReceived, PaymentMethods.Transfer, "CK")]
    [InlineData(PaymentKinds.AdvanceApplied, null, "KHAC")]
    public void Payment_method_code_follows_the_money(string kind, string? method, string expected) =>
        Assert.Equal(expected, EInvoiceRules.PaymentMethodCode(kind, method));

    [Theory]
    [InlineData(null, true)]
    [InlineData(EInvoiceStatuses.Failed, true)]
    [InlineData(EInvoiceStatuses.Pending, false)]
    [InlineData(EInvoiceStatuses.Issued, false)]
    [InlineData(EInvoiceStatuses.Unknown, false)]
    public void Only_a_missing_or_failed_invoice_can_be_requested(string? status, bool expected) =>
        Assert.Equal(expected, EInvoiceRules.CanRequest(status));

    [Theory]
    [InlineData("0101234567", true)]
    [InlineData("0101234567-001", true)]
    [InlineData("010123456", false)]
    [InlineData("0101234567-1", false)]
    [InlineData("MST0101234", false)]
    public void Tax_code_has_ten_digits_and_an_optional_branch_suffix(string taxCode, bool expected) =>
        Assert.Equal(expected, EInvoiceRules.TaxCodeValid(taxCode));

    [Fact]
    public void Success_issues_the_invoice() =>
        Assert.Equal((EInvoiceStatuses.Issued, (string?)null),
            EInvoiceRules.Resolve(EInvoiceProviderStatuses.Success, "Xuất hóa đơn điện tử thành công", Requested, Requested.AddSeconds(5)));

    [Fact]
    public void An_unconfirmed_failure_is_unknown_and_never_resent()
    {
        var (status, _) = EInvoiceRules.Resolve(EInvoiceProviderStatuses.Failed,
            "Hệ thống chưa xác nhận được kết quả phát hành với nhà cung cấp hóa đơn", Requested, Requested.AddMinutes(40));
        Assert.Equal(EInvoiceStatuses.Unknown, status);
        Assert.False(EInvoiceRules.CanRequest(status));
    }

    [Fact]
    public void A_plain_failure_can_be_resent()
    {
        var (status, message) = EInvoiceRules.Resolve(EInvoiceProviderStatuses.Failed, "Dữ liệu không hợp lệ", Requested, Requested.AddMinutes(1));
        Assert.Equal(EInvoiceStatuses.Failed, status);
        Assert.Equal("Dữ liệu không hợp lệ", message);
    }

    [Fact]
    public void A_request_sepay_never_received_fails_only_after_the_grace_period()
    {
        Assert.Equal(EInvoiceStatuses.Pending,
            EInvoiceRules.Resolve(EInvoiceProviderStatuses.NotFound, null, Requested, Requested.AddSeconds(30)).Status);
        Assert.Equal(EInvoiceStatuses.Failed,
            EInvoiceRules.Resolve(EInvoiceProviderStatuses.NotFound, null, Requested, Requested.Add(EInvoiceRules.NotFoundGrace)).Status);
    }

    [Fact]
    public void A_request_pending_too_long_becomes_unknown() =>
        Assert.Equal(EInvoiceStatuses.Unknown,
            EInvoiceRules.Resolve(EInvoiceProviderStatuses.Pending, null, Requested, Requested.Add(EInvoiceRules.PendingLimit)).Status);

    [Fact]
    public async Task Gateway_sends_a_non_draft_untaxed_invoice_with_a_real_boolean()
    {
        var sepay = new StubSePay();
        var gateway = sepay.Gateway();
        var result = await gateway.SubmitAsync(new EInvoiceDraft("DCMS-ref", "2", "C26TSE",
            new DateTimeOffset(2026, 12, 11, 3, 4, 5, TimeSpan.Zero), "CK",
            new EInvoiceBuyer("Nguyễn Văn A", null, null, "Hà Nội", null, "0900000000", "BN0001"),
            [new EInvoiceLine("PT000001-1", "Trám răng", 500_000)]), CancellationToken.None);

        Assert.True(result.Accepted);
        using var body = JsonDocument.Parse(sepay.Bodies["/v1/invoices/create"]);
        var root = body.RootElement;
        Assert.Equal(JsonValueKind.False, root.GetProperty("is_draft").ValueKind);
        Assert.Equal("2026-12-11 10:04:05", root.GetProperty("issued_date").GetString()); // clinic time (UTC+7)
        Assert.Equal("provider-1", root.GetProperty("provider_account_id").GetString());
        Assert.Equal("personal", root.GetProperty("buyer").GetProperty("type").GetString());
        Assert.Equal("Nguyễn Văn A", root.GetProperty("buyer").GetProperty("name").GetString());
        var item = root.GetProperty("items")[0];
        Assert.Equal(-2, item.GetProperty("tax_rate").GetInt32());
        Assert.Equal(500_000, item.GetProperty("unit_price").GetInt64());
        Assert.Equal(1, item.GetProperty("line_number").GetInt32());
    }

    [Fact]
    public async Task Gateway_reports_a_rejection_with_the_sepay_error_code()
    {
        var sepay = new StubSePay { CreateStatus = HttpStatusCode.Conflict,
            CreateBody = """{"success":false,"error":{"code":"EINVOICE_DOCUMENT_EXISTED","message":"Đã tồn tại"}}""" };
        var result = await sepay.Gateway().SubmitAsync(new EInvoiceDraft("DCMS-ref", "2", "C26TSE", DateTimeOffset.UtcNow, "TM",
            new EInvoiceBuyer("A", null, null, null, null, null, null), [new EInvoiceLine("x", "y", 1)]), CancellationToken.None);
        Assert.False(result.Accepted);
        Assert.Equal("EINVOICE_DOCUMENT_EXISTED", result.ErrorCode);
    }

    [Fact]
    public async Task Gateway_renews_an_expired_token_once()
    {
        var sepay = new StubSePay { ExpireFirstToken = true };
        var state = await sepay.Gateway().CheckAsync("DCMS-ref", CancellationToken.None);
        Assert.Equal(EInvoiceProviderStatuses.Success, state.Status);
        Assert.Equal("100481", state.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 12, 11), state.IssuedOn);
        Assert.Equal(2, sepay.TokenRequests);
    }

    [Fact]
    public async Task Gateway_reads_the_series_of_the_configured_template()
    {
        var template = await new StubSePay().Gateway().TemplateAsync(CancellationToken.None);
        Assert.Equal(new EInvoiceTemplate("2", "C26TSE"), template);
    }

    [Fact]
    public void Gateway_is_off_without_credentials()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        Assert.False(new SePayInvoiceGateway(new StubSePay(), configuration).Configured);
    }

    private sealed class StubSePay : HttpMessageHandler, IHttpClientFactory
    {
        public Dictionary<string, string> Bodies { get; } = [];
        public HttpStatusCode CreateStatus { get; init; } = HttpStatusCode.OK;
        public string CreateBody { get; init; } = """{"success":true,"data":{"tracking_code":"DCMS-ref"}}""";
        public bool ExpireFirstToken { get; init; }
        public int TokenRequests { get; private set; }

        public SePayInvoiceGateway Gateway() => new(this, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SePayInvoice:BaseUrl"] = "https://sepay.test",
            ["SePayInvoice:ClientId"] = "id",
            ["SePayInvoice:ClientSecret"] = "secret"
        }).Build());

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Content is not null) Bodies[path] = await request.Content.ReadAsStringAsync(ct);
            if (path == "/v1/token")
            {
                TokenRequests++;
                return Json(HttpStatusCode.OK, $$$"""{"success":true,"data":{"access_token":"token-{{{TokenRequests}}}","token_type":"Bearer","expires_in":86400}}""");
            }
            if (ExpireFirstToken && request.Headers.Authorization?.Parameter == "token-1")
                return Json(HttpStatusCode.Unauthorized, """{"success":false,"error":{"code":"TOKEN_EXPIRED","message":"expired"}}""");
            return path switch
            {
                "/v1/provider-accounts" => Json(HttpStatusCode.OK, """{"data":{"items":[{"id":"provider-0","active":false},{"id":"provider-1","active":true}]}}"""),
                "/v1/provider-accounts/provider-1" => Json(HttpStatusCode.OK,
                    """{"success":true,"data":{"templates":[{"template_code":"1","invoice_series":"C26TAA"},{"template_code":"2","invoice_series":"C26TSE"}]}}"""),
                "/v1/invoices/create" => Json(CreateStatus, CreateBody),
                "/v1/invoices/create/check/DCMS-ref" => Json(HttpStatusCode.OK,
                    """{"success":true,"data":{"status":"Success","message":"ok","invoice":{"invoice_number":"100481","invoice_series":"C26TSE","issued_date":"2026-12-11"}}}"""),
                _ => Json(HttpStatusCode.NotFound, """{"success":false,"error":{"code":"NOT_FOUND","message":"?"}}""")
            };
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
