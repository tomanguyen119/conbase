using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Conbase.Application.Finance;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Integrations;

/// <summary>
/// Bank connection contract v1 (docs/06-api.md "Kết nối API ngân hàng"), for a bank API gateway or an in-house adapter in front of a bank's
/// host-to-host service: GET {base}/accounts/{accountNo}/transactions?from=yyyy-MM-dd&amp;to=yyyy-MM-dd&amp;page=n with "Authorization: Bearer &lt;secret&gt;"
/// (and "X-Client-Id" when set) answering
/// {"accountNo", "currency", "items":[{"date","direction":"IN|OUT"(or C/D, CREDIT/DEBIT),"amount","reference","description","counterpartyName",
/// "counterpartyAccount","balance"}], "nextPage": n|null}. Requests go through the outbound guard; errors never carry the secret or the body.
/// </summary>
public sealed class BankApiJsonConnector(IHttpClientFactory factory, ILogger<BankApiJsonConnector> log) : IBankApiConnector
{
    public const string HttpClientName = "bankapi";
    public const string ProviderCode = "CONBASE_JSON";
    private const int MaxPages = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Code => ProviderCode;
    public string Name => "API chuẩn Conbase (JSON)";
    public string Description => "Cổng kết nối ngân hàng hoặc bộ chuyển đổi nội bộ trả giao dịch theo chuẩn Conbase v1 (HTTPS, khóa Bearer).";
    public bool NeedsBaseUrl => true;
    public bool NeedsSecret => true;
    public bool UsesClientId => true;

    private sealed record Item(string? Date, string? Direction, decimal? Amount, string? Reference, string? Description, string? CounterpartyName,
        string? CounterpartyAccount, decimal? Balance);
    private sealed record Page(string? AccountNo, string? Currency, List<Item>? Items, int? NextPage);

    public async Task<BankApiResult> FetchAsync(BankApiRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(r.BaseUrl) || string.IsNullOrEmpty(r.Secret)) throw new BankApiException("Kết nối chưa có địa chỉ máy chủ hoặc khóa bí mật.");
        var items = new List<BankApiTransaction>();
        string? account = null, currency = null;
        int? page = 1;
        for (var i = 0; page is { } p && i < MaxPages; i++)
        {
            var url = $"{r.BaseUrl}/accounts/{Uri.EscapeDataString(r.AccountNo)}/transactions?from={r.From:yyyy-MM-dd}&to={r.To:yyyy-MM-dd}&page={p}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", r.Secret);
            if (!string.IsNullOrEmpty(r.ClientId)) req.Headers.TryAddWithoutValidation("X-Client-Id", r.ClientId);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpResponseMessage res;
            try { res = await factory.CreateClient(HttpClientName).SendAsync(req, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning("Bank API unreachable ({Error})", ex.GetType().Name);
                throw new BankApiException("Không kết nối được máy chủ ngân hàng (mạng, chứng chỉ hoặc hết thời gian chờ).");
            }
            using (res)
            {
                if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new BankApiException("Ngân hàng từ chối khóa truy cập (401/403).");
                if (res.StatusCode == HttpStatusCode.NotFound) throw new BankApiException("Ngân hàng không tìm thấy tài khoản hoặc địa chỉ API (404).");
                if (!res.IsSuccessStatusCode) throw new BankApiException($"Máy chủ ngân hàng trả lỗi {(int)res.StatusCode}.");
                Page? body;
                try { body = await res.Content.ReadFromJsonAsync<Page>(Json, ct); }
                catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
                {
                    log.LogWarning("Bank API returned invalid JSON ({Error})", ex.GetType().Name);
                    throw new BankApiException("Dữ liệu ngân hàng trả về không đúng định dạng JSON của chuẩn kết nối.");
                }
                if (body?.Items is null) throw new BankApiException("Dữ liệu ngân hàng trả về thiếu danh sách 'items'.");
                account ??= body.AccountNo;
                currency ??= body.Currency;
                foreach (var it in body.Items)
                {
                    var n = items.Count + 1;
                    if (!DateOnly.TryParseExact(it.Date?.Length >= 10 ? it.Date[..10] : it.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                        throw new BankApiException($"Giao dịch thứ {n}: ngày không đúng dạng yyyy-MM-dd.");
                    var dir = it.Direction?.Trim().ToUpperInvariant() switch
                    {
                        "IN" or "C" or "CR" or "CREDIT" => "IN",
                        "OUT" or "D" or "DR" or "DEBIT" => "OUT",
                        _ => throw new BankApiException($"Giao dịch thứ {n}: chiều tiền không hợp lệ."),
                    };
                    if (it.Amount is not { } amount) throw new BankApiException($"Giao dịch thứ {n}: thiếu số tiền.");
                    items.Add(new BankApiTransaction(d, dir, Math.Abs(amount), it.Reference, it.Description, it.CounterpartyName, it.CounterpartyAccount, it.Balance));
                    if (items.Count > BankConnectionService.MaxLines) throw new BankApiException($"Ngân hàng trả về quá {BankConnectionService.MaxLines} giao dịch.");
                }
                page = body.NextPage is { } next && next > p ? next : null;
            }
        }
        if (page is not null) throw new BankApiException($"Dữ liệu ngân hàng vượt quá {MaxPages} trang.");
        return new BankApiResult(account, currency, items);
    }
}
