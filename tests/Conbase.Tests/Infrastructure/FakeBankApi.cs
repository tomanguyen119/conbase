using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Conbase.Tests.Infrastructure;

/// <summary>
/// Stands in for a bank gateway speaking the Conbase bank connection contract v1 (named client "bankapi"):
/// GET {base}/accounts/{accountNo}/transactions?from&amp;to&amp;page → { accountNo, currency, items, nextPage }. Items are kept per account number.
/// </summary>
public sealed class FakeBankApi
{
    public ConcurrentDictionary<string, List<object>> Items { get; } = new();
    public string? AccountOverride { get; set; }
    public string Currency { get; set; } = "VND";
    public HttpStatusCode? FailWith { get; set; }
    public int PageSize { get; set; } = 2;
    public ConcurrentQueue<(string Url, string? Authorization, string? ClientId)> Calls { get; } = new();

    /// <summary>SePay API v1 (host my.sepay.vn): transactions as SePay lists them (strings, newest first), all accounts of the token together.</summary>
    public ConcurrentQueue<object> SePayTransactions { get; } = new();
    /// <summary>Number of 429 answers SePay gives before answering (rate limit).</summary>
    public int SePayThrottle { get; set; }

    internal HttpResponseMessage Handle(HttpRequestMessage req)
    {
        var uri = req.RequestUri!;
        Calls.Enqueue((uri.ToString(), req.Headers.Authorization?.ToString(), req.Headers.TryGetValues("X-Client-Id", out var v) ? v.First() : null));
        if (FailWith is { } code) return new HttpResponseMessage(code) { Content = new StringContent("{\"error\":\"internal detail\"}") };
        if (uri.Host == "my.sepay.vn")
        {
            if (SePayThrottle > 0)
            {
                SePayThrottle--;
                var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r.Headers.TryAddWithoutValidation("x-sepay-userapi-retry-after", "1");
                return r;
            }
            if (uri.AbsolutePath != "/userapi/transactions/list") return new HttpResponseMessage(HttpStatusCode.NotFound);
            var q = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
            var list = SePayTransactions.Where(t => !q.TryGetValue("account_number", out var a)
                || JsonSerializer.SerializeToElement(t).GetProperty("account_number").GetString() == a).Reverse().ToList();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { status = 200, error = (string?)null, messages = new { success = true }, transactions = list }),
                    Encoding.UTF8, "application/json"),
            };
        }
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        var i = Array.IndexOf(parts, "accounts");
        if (i < 0 || i + 2 >= parts.Length || parts[i + 2] != "transactions") return new HttpResponseMessage(HttpStatusCode.NotFound);
        var account = Uri.UnescapeDataString(parts[i + 1]);
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
        var all = Items.TryGetValue(account, out var l) ? l : [];
        var page = int.Parse(query.GetValueOrDefault("page", "1"));
        var items = all.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        int? next = page * PageSize < all.Count ? page + 1 : null;
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { accountNo = AccountOverride ?? account, currency = Currency, items, nextPage = next }),
                Encoding.UTF8, "application/json"),
        };
    }
}

public sealed class FakeBankApiHandler(FakeBankApi bank) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(bank.Handle(request));
}
