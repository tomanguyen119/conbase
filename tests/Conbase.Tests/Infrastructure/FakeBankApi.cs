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

    internal HttpResponseMessage Handle(HttpRequestMessage req)
    {
        var uri = req.RequestUri!;
        Calls.Enqueue((uri.ToString(), req.Headers.Authorization?.ToString(), req.Headers.TryGetValues("X-Client-Id", out var v) ? v.First() : null));
        if (FailWith is { } code) return new HttpResponseMessage(code) { Content = new StringContent("{\"error\":\"internal detail\"}") };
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
