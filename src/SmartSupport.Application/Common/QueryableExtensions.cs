using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Common;

public static class QueryableExtensions
{
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query, PageQuery paging, CancellationToken ct = default)
    {
        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((paging.Page - 1) * paging.PageSize)
            .Take(paging.PageSize)
            .ToListAsync(ct);

        return new PagedResult<T>
        {
            Items = items,
            Page = paging.Page,
            PageSize = paging.PageSize,
            TotalCount = total
        };
    }

    /// <summary>
    /// Applies sorting from a whitelist of allowed keys, so clients can never sort by
    /// arbitrary (possibly sensitive or unindexed) columns.
    /// </summary>
    public static IQueryable<T> ApplySort<T>(
        this IQueryable<T> query,
        PageQuery paging,
        IReadOnlyDictionary<string, Expression<Func<T, object?>>> allowed,
        string defaultKey)
    {
        var key = paging.SortBy is not null && allowed.ContainsKey(paging.SortBy) ? paging.SortBy : defaultKey;
        var selector = allowed[key];
        return paging.IsDescending ? query.OrderByDescending(selector) : query.OrderBy(selector);
    }
}
