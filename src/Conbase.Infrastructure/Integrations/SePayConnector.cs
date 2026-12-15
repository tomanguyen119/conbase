using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Conbase.Application.Finance;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Integrations;

/// <summary>Operator settings (section Integrations:SePay). ApiBaseUrl is fixed to SePay's API v1 unless the operator changes it.</summary>
public sealed class SePayOptions
{
    public string ApiBaseUrl { get; set; } = "https://my.sepay.vn/userapi";
    /// <summary>When not empty, webhooks are accepted only from these addresses (SePay publishes its sender IPs). Empty = key only.</summary>
    public string[] WebhookAllowedIps { get; set; } = [];
}

/// <summary>
/// SePay API v1 (docs.sepay.vn "API giao dịch"): GET {ApiBaseUrl}/transactions/list?account_number=&amp;transaction_date_min=&amp;transaction_date_max=&amp;limit=5000
/// with "Authorization: Bearer &lt;API token&gt;". Used to catch up on webhooks that did not arrive (the connection's schedule, or "Lấy ngay"): the same
/// SePay id is stored once, so a transaction received by webhook is skipped. 429 is retried after SePay's x-sepay-userapi-retry-after (at most twice,
/// at most 10 s). The token is never logged; errors never carry the response body.
/// </summary>
public sealed class SePayConnector(IHttpClientFactory factory, SePayOptions options, ILogger<SePayConnector> log) : IBankApiConnector
{
    public const int Limit = 5000;

    public string Code => SePay.ProviderCode;
    public string Name => "SePay";
    public string Description => "Cổng SePay (sepay.vn) – nhận giao dịch tức thì qua webhook và lấy bù định kỳ qua API giao dịch (API Token của SePay). Chỉ tài khoản VND.";
    public bool NeedsBaseUrl => false;
    public bool NeedsSecret => true;
    public bool UsesClientId => false;

    private sealed record Txn(string? Id, string? AccountNumber, string? SubAccount, string? TransactionDate, string? AmountIn, string? AmountOut,
        string? Accumulated, string? TransactionContent, string? ReferenceNumber);

    public async Task<BankApiResult> FetchAsync(BankApiRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(r.Secret)) throw new BankApiException("Kết nối chưa có API Token của SePay.");
        if (!r.CurrencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase)) throw new BankApiException("SePay chỉ hỗ trợ tài khoản VND.");
        var url = $"{options.ApiBaseUrl.TrimEnd('/')}/transactions/list?account_number={Uri.EscapeDataString(r.AccountNo)}" +
                  $"&transaction_date_min={r.From:yyyy-MM-dd}&transaction_date_max={r.To.AddDays(1):yyyy-MM-dd}&limit={Limit}";
        using var doc = await GetAsync(url, r.Secret, ct);
        if (!doc.RootElement.TryGetProperty("transactions", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new BankApiException("Dữ liệu SePay trả về thiếu danh sách 'transactions'.");
        if (list.GetArrayLength() >= Limit) throw new BankApiException($"SePay trả về từ {Limit} giao dịch trở lên – giảm số ngày lấy lùi.");
        var items = new List<BankApiTransaction>();
        var n = 0;
        foreach (var e in list.EnumerateArray())
        {
            n++;
            var t = new Txn(Text(e, "id"), Text(e, "account_number"), Text(e, "sub_account"), Text(e, "transaction_date"), Text(e, "amount_in"),
                Text(e, "amount_out"), Text(e, "accumulated"), Text(e, "transaction_content"), Text(e, "reference_number"));
            if (!SePay.ForAccount(t.AccountNumber, t.SubAccount, r.AccountNo)) continue; // a token can see other accounts
            if (t.Id is null || !long.TryParse(t.Id, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                throw new BankApiException($"Giao dịch SePay thứ {n}: thiếu mã giao dịch.");
            if (!SePay.TryDate(t.TransactionDate, out var date)) throw new BankApiException($"Giao dịch SePay thứ {n}: ngày không đúng dạng yyyy-MM-dd.");
            if (date < r.From || date > r.To) continue;
            var hasIn = SePay.TryAmount(t.AmountIn, out var amountIn);
            var hasOut = SePay.TryAmount(t.AmountOut, out var amountOut);
            if (hasIn == hasOut) throw new BankApiException($"Giao dịch SePay thứ {n}: phải có đúng một trong tiền vào / tiền ra, tính bằng đồng.");
            decimal? balance = SePay.TryAmount(t.Accumulated, out var acc, allowZero: true) ? acc : null;
            items.Add(new BankApiTransaction(date, hasIn ? "IN" : "OUT", hasIn ? amountIn : amountOut, t.ReferenceNumber, t.TransactionContent, null, null,
                balance, t.Id));
        }
        // SePay lists newest first; statements are kept oldest first
        items.Reverse();
        return new BankApiResult(null, "VND", items);
    }

    private static string? Text(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null
        : v.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(v.GetString()) ? null : v.GetString()!.Trim(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        };

    private async Task<JsonDocument> GetAsync(string url, string token, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpResponseMessage res;
            try { res = await factory.CreateClient(BankApiJsonConnector.HttpClientName).SendAsync(req, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning("SePay API unreachable ({Error})", ex.GetType().Name);
                throw new BankApiException("Không kết nối được SePay (mạng, chứng chỉ hoặc hết thời gian chờ).");
            }
            using (res)
            {
                if (res.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var wait = res.Headers.TryGetValues("x-sepay-userapi-retry-after", out var v) && int.TryParse(v.FirstOrDefault(), out var s) ? s : 1;
                    if (attempt >= 2 || wait > 10) throw new BankApiException("SePay đang giới hạn số lần gọi (429) – thử lại sau ít phút.");
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, wait)), ct);
                    continue;
                }
                if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new BankApiException("SePay từ chối API Token (401/403).");
                if (!res.IsSuccessStatusCode) throw new BankApiException($"SePay trả lỗi {(int)res.StatusCode}.");
                try
                {
                    await using var stream = await res.Content.ReadAsStreamAsync(ct);
                    return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                }
                catch (JsonException ex)
                {
                    log.LogWarning("SePay API returned invalid JSON ({Error})", ex.GetType().Name);
                    throw new BankApiException("Dữ liệu SePay trả về không phải JSON hợp lệ.");
                }
            }
        }
    }
}
