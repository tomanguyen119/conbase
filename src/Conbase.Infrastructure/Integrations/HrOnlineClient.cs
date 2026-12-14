using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Conbase.Application.Integrations;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Integrations;

/// <summary>
/// HTTP client for the HrOnline connector contract v1 (docs/06-api.md): GET {base}/departments, /employees, /labor-costs?period=yyyy-MM,
/// each answering {"items":[…], "nextPage": n|null}. Authentication: "Authorization: Bearer &lt;key&gt;".
/// Errors are reported without the key or the response body; the response size and page count are capped.
/// </summary>
public sealed class HrOnlineClient(IHttpClientFactory factory, ILogger<HrOnlineClient> log) : IHrOnlineClient
{
    public const string HttpClientName = "hronline";
    private const int MaxPages = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Page<T>(List<T>? Items, int? NextPage);

    public Task<IReadOnlyList<HrDepartment>> DepartmentsAsync(HrEndpoint e, CancellationToken ct = default) => GetAllAsync<HrDepartment>(e, "departments", null, ct);
    public Task<IReadOnlyList<HrEmployee>> EmployeesAsync(HrEndpoint e, CancellationToken ct = default) => GetAllAsync<HrEmployee>(e, "employees", null, ct);
    public Task<IReadOnlyList<HrLaborCost>> LaborCostsAsync(HrEndpoint e, string period, CancellationToken ct = default) =>
        GetAllAsync<HrLaborCost>(e, "labor-costs", $"period={Uri.EscapeDataString(period)}", ct);

    private async Task<IReadOnlyList<T>> GetAllAsync<T>(HrEndpoint e, string resource, string? query, CancellationToken ct)
    {
        var all = new List<T>();
        int? page = 1;
        for (var i = 0; page is { } p && i < MaxPages; i++)
        {
            var url = $"{e.BaseUrl}/{resource}?{(query is null ? "" : query + "&")}page={p}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", e.ApiKey);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpResponseMessage res;
            try { res = await factory.CreateClient(HttpClientName).SendAsync(req, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning(ex, "HrOnline {Resource} unreachable", resource);
                throw new HrOnlineException("Không kết nối được HrOnline (mạng hoặc hết thời gian chờ).");
            }
            using (res)
            {
                if (res.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    throw new HrOnlineException("HrOnline từ chối khóa API (401/403).");
                if (!res.IsSuccessStatusCode)
                    throw new HrOnlineException($"HrOnline trả lỗi {(int)res.StatusCode} khi đọc {resource}.");
                Page<T>? body;
                try { body = await res.Content.ReadFromJsonAsync<Page<T>>(Json, ct); }
                catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
                {
                    log.LogWarning(ex, "HrOnline {Resource} returned invalid JSON", resource);
                    throw new HrOnlineException($"Dữ liệu {resource} từ HrOnline không đúng định dạng.");
                }
                if (body?.Items is null) throw new HrOnlineException($"Dữ liệu {resource} từ HrOnline thiếu danh sách 'items'.");
                all.AddRange(body.Items);
                if (all.Count > 100_000) throw new HrOnlineException($"Dữ liệu {resource} vượt quá 100.000 dòng.");
                page = body.NextPage is { } n && n > p ? n : null;
            }
        }
        if (page is not null) throw new HrOnlineException($"Dữ liệu {resource} vượt quá {MaxPages} trang.");
        return all;
    }
}
