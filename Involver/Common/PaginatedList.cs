using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

namespace Involver.Common;

public class PaginatedList<T> : List<T>
{
    public int PageIndex { get; private set; }
    public int TotalPages { get; private set; }

    /// <summary>
    /// 符合條件的總筆數（所有頁面合計）
    /// </summary>
    public int TotalCount { get; private set; }

    public PaginatedList(List<T> items, int count, int pageIndex, int pageSize)
    {
        PageIndex = pageIndex;
        TotalCount = count;
        TotalPages = (int)Math.Ceiling(count / (double)pageSize);

        this.AddRange(items);
    }

    public bool HasPreviousPage
    {
        get
        {
            return (PageIndex > 1);
        }
    }

    public bool HasNextPage
    {
        get
        {
            return (PageIndex < TotalPages);
        }
    }

    /// <summary>
    /// 先計算總筆數，再取出指定頁的資料
    /// </summary>
    /// <param name="source">已排序的查詢</param>
    /// <param name="pageIndex">要取的頁碼（從 1 開始）；超出範圍時改成最接近的有效頁碼</param>
    /// <param name="pageSize">每頁筆數</param>
    /// <param name="cancellationToken">取消權杖；讀者離開頁面時停止查詢</param>
    /// <returns>指定頁的資料與分頁資訊</returns>
    public static async Task<PaginatedList<T>> CreateAsync(
        IQueryable<T> source, int pageIndex, int pageSize, CancellationToken cancellationToken)
    {
        var count = await source.CountAsync(cancellationToken);
        return await CreateAsync(source, count, pageIndex, pageSize, cancellationToken);
    }

    /// <summary>
    /// 用已知的總筆數（例如快取的結果）取出指定頁的資料，不再查詢總數
    /// </summary>
    /// <param name="source">已排序的查詢</param>
    /// <param name="count">符合條件的總筆數</param>
    /// <param name="pageIndex">要取的頁碼（從 1 開始）；超出範圍時改成最接近的有效頁碼</param>
    /// <param name="pageSize">每頁筆數</param>
    /// <param name="cancellationToken">取消權杖；讀者離開頁面時停止查詢</param>
    /// <returns>指定頁的資料與分頁資訊</returns>
    public static async Task<PaginatedList<T>> CreateAsync(
        IQueryable<T> source, int count, int pageIndex, int pageSize, CancellationToken cancellationToken)
    {
        var totalPages = (int)Math.Ceiling(count / (double)pageSize);
        pageIndex = Math.Max(1, Math.Min(pageIndex, totalPages));

        var items = await source
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PaginatedList<T>(items, count, pageIndex, pageSize);
    }
}