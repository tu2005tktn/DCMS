using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DCMS.Application.Features.Finance;
using DCMS.Domain.Common;
using DCMS.Domain.Features.Finance;
using Microsoft.Extensions.Configuration;

namespace DCMS.Infrastructure.Features.Finance;

// SePay eInvoice API (https://developer.sepay.vn/vi/einvoice-api/v1/tong-quan). Configuration (from .env):
//   SePayInvoice:BaseUrl            https://einvoice-api-sandbox.sepay.vn or https://einvoice-api.sepay.vn
//   SePayInvoice:ClientId/ClientSecret
//   SePayInvoice:ProviderAccountId  optional; the first active provider account when empty
//   SePayInvoice:TemplateCode       optional; "2" (hóa đơn bán hàng) by default
// Requests are asynchronous on SePay's side: SubmitAsync only queues, CheckAsync reports the outcome.
public sealed class SePayInvoiceGateway(IHttpClientFactory clients, IConfiguration configuration) : IEInvoiceGateway
{
    private static readonly TimeSpan TemplateLifetime = TimeSpan.FromHours(1);
    private readonly SemaphoreSlim gate = new(1, 1);
    private string? token;
    private DateTimeOffset tokenExpiresAt;
    private EInvoiceTemplate? template;
    private string? providerAccountId;
    private DateTimeOffset templateExpiresAt;

    private string BaseUrl => (configuration["SePayInvoice:BaseUrl"] ?? "").Trim().TrimEnd('/');
    private string ClientId => configuration["SePayInvoice:ClientId"] ?? "";
    private string ClientSecret => configuration["SePayInvoice:ClientSecret"] ?? "";
    private string TemplateCode => string.IsNullOrWhiteSpace(configuration["SePayInvoice:TemplateCode"]) ? "2" : configuration["SePayInvoice:TemplateCode"]!.Trim();

    public bool Configured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public async Task<EInvoiceTemplate> TemplateAsync(CancellationToken ct)
    {
        if (template is not null && DateTimeOffset.UtcNow < templateExpiresAt) return template;
        var account = await ProviderAccountAsync(ct);
        using var json = await ReadAsync(await SendAsync(() => new(HttpMethod.Get, $"v1/provider-accounts/{account}"), ct), ct);
        if (!json.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("templates", out var templates))
            throw new HttpRequestException("SePay không trả mẫu hóa đơn của tài khoản nhà cung cấp.");
        foreach (var item in templates.EnumerateArray())
        {
            if (Text(item, "template_code") != TemplateCode) continue;
            var series = Text(item, "invoice_series");
            if (string.IsNullOrEmpty(series)) break;
            template = new(TemplateCode, series);
            templateExpiresAt = DateTimeOffset.UtcNow.Add(TemplateLifetime);
            return template;
        }
        throw new HttpRequestException($"Tài khoản hóa đơn SePay không có mẫu số {TemplateCode}.");
    }

    public async Task<EInvoiceSubmitResult> SubmitAsync(EInvoiceDraft draft, CancellationToken ct)
    {
        var account = await ProviderAccountAsync(ct);
        var body = new
        {
            template_code = draft.TemplateCode,
            invoice_series = draft.InvoiceSeries,
            issued_date = draft.IssuedAt.ToOffset(ClinicTime.Offset).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            currency = "VND",
            provider_account_id = account,
            reference_code = draft.ReferenceCode,
            payment_method = draft.PaymentMethod,
            is_draft = false,
            buyer = new
            {
                type = string.IsNullOrEmpty(draft.Buyer.TaxCode) ? "personal" : "company",
                name = draft.Buyer.Name,
                legal_name = draft.Buyer.LegalName,
                tax_code = draft.Buyer.TaxCode,
                address = draft.Buyer.Address,
                email = draft.Buyer.Email,
                phone = draft.Buyer.Phone,
                buyer_code = draft.Buyer.BuyerCode
            },
            // Dental treatment is a medical service, not subject to VAT (tax_rate -2).
            items = draft.Lines.Select((line, index) => new
            {
                line_number = index + 1,
                line_type = 1,
                item_code = line.Code,
                item_name = line.Name,
                unit = "Lần",
                quantity = 1,
                unit_price = line.AmountVnd,
                tax_rate = -2
            }).ToArray()
        };
        using var response = await SendAsync(() => new(HttpMethod.Post, "v1/invoices/create") { Content = JsonContent.Create(body) }, ct);
        if (response.IsSuccessStatusCode) return new(true, null, null);
        var (code, message) = await ErrorAsync(response, ct);
        return new(false, code, message);
    }

    public async Task<EInvoiceProviderState> CheckAsync(string referenceCode, CancellationToken ct)
    {
        using var response = await SendAsync(() => new(HttpMethod.Get, $"v1/invoices/create/check/{Uri.EscapeDataString(referenceCode)}"), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return new(EInvoiceProviderStatuses.NotFound, null, null, null, null);
        using var json = await ReadAsync(response, ct);
        var data = json.RootElement.GetProperty("data");
        var status = Text(data, "status") switch
        {
            "Success" => EInvoiceProviderStatuses.Success,
            "Failed" => EInvoiceProviderStatuses.Failed,
            _ => EInvoiceProviderStatuses.Pending
        };
        string? series = null, number = null;
        DateOnly? issuedOn = null;
        if (data.TryGetProperty("invoice", out var invoice) && invoice.ValueKind == JsonValueKind.Object)
        {
            series = Text(invoice, "invoice_series");
            number = Text(invoice, "invoice_number");
            if (number is "0" or "") number = null;
            if (DateOnly.TryParseExact(Text(invoice, "issued_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                issuedOn = day;
        }
        return new(status, Text(data, "message"), series, number, issuedOn);
    }

    public async Task<byte[]?> DownloadPdfAsync(string referenceCode, CancellationToken ct)
    {
        using var response = await SendAsync(() => new(HttpMethod.Get, $"v1/invoices/{Uri.EscapeDataString(referenceCode)}/download?type=pdf"), ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        using var json = await ReadAsync(response, ct);
        var content = Text(json.RootElement.GetProperty("data"), "content");
        return string.IsNullOrEmpty(content) ? null : Convert.FromBase64String(content);
    }

    private async Task<string> ProviderAccountAsync(CancellationToken ct)
    {
        var configured = configuration["SePayInvoice:ProviderAccountId"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        if (providerAccountId is not null) return providerAccountId;
        using var json = await ReadAsync(await SendAsync(() => new(HttpMethod.Get, "v1/provider-accounts"), ct), ct);
        foreach (var item in json.RootElement.GetProperty("data").GetProperty("items").EnumerateArray())
            if (item.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True && Text(item, "id") is { Length: > 0 } id)
                return providerAccountId = id;
        throw new HttpRequestException("Tài khoản SePay chưa có nhà cung cấp hóa đơn đang hoạt động.");
    }

    // Sends with the cached token; on 401 the token is renewed once (SePay answers TOKEN_EXPIRED after 24 h).
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> build, CancellationToken ct)
    {
        var client = Client();
        for (var attempt = 0; ; attempt++)
        {
            var bearer = await TokenAsync(client, attempt > 0, ct);
            using var request = build();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            var response = await client.SendAsync(request, ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) return response;
            response.Dispose();
        }
    }

    private async Task<string> TokenAsync(HttpClient client, bool renew, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!renew && token is not null && DateTimeOffset.UtcNow < tokenExpiresAt) return token;
            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/token");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ClientId}:{ClientSecret}")));
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("SePay từ chối thông tin xác thực hóa đơn điện tử.");
            using var json = await ReadAsync(response, ct, dispose: false);
            var data = json.RootElement.GetProperty("data");
            token = Text(data, "access_token") ?? throw new JsonException("SePay không trả access_token.");
            var lifetime = data.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var seconds) ? seconds : 3600;
            // Renew a few minutes early so a request never starts with a token about to expire.
            tokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, lifetime - 300));
            return token;
        }
        finally { gate.Release(); }
    }

    private HttpClient Client()
    {
        if (!Configured) throw new InvalidOperationException("SePay eInvoice chưa được cấu hình trên máy chủ.");
        var client = clients.CreateClient("sepay-einvoice");
        client.BaseAddress = new Uri(BaseUrl + "/");
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken ct, bool dispose = true)
    {
        try
        {
            if (!response.IsSuccessStatusCode)
            {
                var (code, message) = await ErrorAsync(response, ct);
                throw new HttpRequestException($"SePay trả lỗi {(int)response.StatusCode} {code}: {message}");
            }
            return await response.Content.ReadFromJsonAsync<JsonDocument>(ct) ?? throw new JsonException("SePay không trả dữ liệu.");
        }
        finally { if (dispose) response.Dispose(); }
    }

    // SePay errors: {"success": false, "error": {"code": "...", "message": "..."}}.
    private static async Task<(string Code, string Message)> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var fallback = ($"HTTP_{(int)response.StatusCode}", "SePay từ chối yêu cầu.");
        try
        {
            using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
            if (json is null || !json.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object) return fallback;
            return (Text(error, "code") ?? fallback.Item1, Text(error, "message") ?? fallback.Item2);
        }
        catch (JsonException) { return fallback; }
    }

    private static string? Text(JsonElement element, string name) =>
        !element.TryGetProperty(name, out var value) ? null : value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
}
