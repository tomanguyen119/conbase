namespace Conbase.Shared;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long Total);

/// <summary>Standard list query. Sort is validated against a whitelist by each repository.</summary>
public class ListQuery
{
    private int _page = 1;
    private int _pageSize = 20;

    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? Sort { get; set; }
    public bool Desc { get; set; }

    public int Page { get => _page; set => _page = value switch { < 1 => 1, > 1_000_000 => 1_000_000, _ => value }; }
    public int PageSize { get => _pageSize; set => _pageSize = value switch { < 1 => 20, > 200 => 200, _ => value }; }
    public int Offset => (Page - 1) * PageSize;

    /// <summary>Returns the SQL column for the requested sort key or the default. Never interpolates user input.</summary>
    public string ResolveSort(IReadOnlyDictionary<string, string> whitelist, string defaultColumn)
    {
        var col = Sort is not null && whitelist.TryGetValue(Sort, out var c) ? c : defaultColumn;
        return $"{col} {(Desc ? "DESC" : "ASC")}";
    }
}

public sealed record ApiError(string Code, string Message, IReadOnlyDictionary<string, string[]>? Details = null);

public sealed record ApiResponse<T>(bool Success, T? Data, ApiError? Error, string? TraceId)
{
    public static ApiResponse<T> Ok(T data, string? traceId = null) => new(true, data, null, traceId);
}
