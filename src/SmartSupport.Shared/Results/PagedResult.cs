namespace SmartSupport.Shared.Results;

public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public required int TotalCount { get; init; }

    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;
}

/// <summary>Common query-string parameters for list endpoints.</summary>
public class PageQuery
{
    public const int MaxPageSize = 100;
    private int _page = 1;
    private int _pageSize = 20;

    public int Page
    {
        get => _page;
        set => _page = value < 1 ? 1 : value;
    }

    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value switch { < 1 => 20, > MaxPageSize => MaxPageSize, _ => value };
    }

    /// <summary>Free-text search term.</summary>
    public string? Search { get; set; }

    /// <summary>Property to sort by; each endpoint whitelists the values it accepts.</summary>
    public string? SortBy { get; set; }

    /// <summary>"asc" or "desc" (default).</summary>
    public string? SortDirection { get; set; }

    public bool IsDescending => !string.Equals(SortDirection, "asc", StringComparison.OrdinalIgnoreCase);
}
