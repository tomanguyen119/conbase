using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Conbase.Tests.Infrastructure;

/// <summary>
/// Stands in for HrOnline over HTTP (named client "hronline"), speaking connector contract v1:
/// GET {base}/departments|employees|labor-costs?period=yyyy-MM&amp;page=N → { items, nextPage }. Pages hold <see cref="PageSize"/> rows.
/// </summary>
public sealed class FakeHrOnline
{
    public List<object> Departments { get; set; } = [];
    public List<object> Employees { get; set; } = [];
    public Dictionary<string, List<object>> LaborCosts { get; } = new();
    public HttpStatusCode? FailWith { get; set; }
    public int PageSize { get; set; } = 2;
    public ConcurrentQueue<(string Url, string? Authorization)> Calls { get; } = new();

    public void Reset()
    {
        Departments = []; Employees = []; LaborCosts.Clear(); FailWith = null; PageSize = 2; Calls.Clear();
    }

    internal HttpResponseMessage Handle(HttpRequestMessage req)
    {
        var uri = req.RequestUri!;
        Calls.Enqueue((uri.ToString(), req.Headers.Authorization?.ToString()));
        if (FailWith is { } code) return new HttpResponseMessage(code) { Content = new StringContent("{\"error\":\"internal detail\"}") };
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
        var resource = uri.AbsolutePath.TrimEnd('/').Split('/').Last();
        var all = resource switch
        {
            "departments" => Departments,
            "employees" => Employees,
            "labor-costs" => LaborCosts.TryGetValue(query.GetValueOrDefault("period", ""), out var l) ? l : [],
            _ => null,
        };
        if (all is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        var page = int.Parse(query.GetValueOrDefault("page", "1"));
        var items = all.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        int? next = page * PageSize < all.Count ? page + 1 : null;
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { items, nextPage = next }), Encoding.UTF8, "application/json"),
        };
    }
}

public sealed class FakeHrOnlineHandler(FakeHrOnline hr) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(hr.Handle(request));
}
