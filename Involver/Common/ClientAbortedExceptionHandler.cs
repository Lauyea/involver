using System.Data.Common;

using Microsoft.AspNetCore.Diagnostics;

namespace Involver.Common;

/// <summary>
/// 讀者（或爬蟲）在伺服器回應前關掉連線，正在跑的資料庫查詢因此被取消時，回 499 結束請求，不轉到錯誤頁，也不記成例外。
/// </summary>
/// <remarks>
/// <para>
/// <c>UseExceptionHandler</c> 本身只把 <see cref="OperationCanceledException"/> 當成讀者離開。
/// SqlClient 被 <c>RequestAborted</c> 取消時丟的卻是 <c>SqlException: Operation cancelled by user.</c>，
/// 沒有這個 handler 的話會被當成一般錯誤：記一筆 exception、轉到 <c>/Error</c> 重新執行，原本的頁面名稱也被蓋掉。
/// </para>
/// <para>
/// 從 .NET 10 開始，<see cref="IExceptionHandler.TryHandleAsync"/> 回傳 <c>true</c> 時，middleware 預設不記錄例外。
/// 被取消的查詢仍會在 Application Insights 留下一筆失敗的 SQL dependency，告警 #4 用請求的 499 排除。
/// </para>
/// </remarks>
public sealed class ClientAbortedExceptionHandler(ILogger<ClientAbortedExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>
    /// 讀者已經離開時，把資料庫取消造成的例外當成已處理
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <param name="exception">頁面或 API 丟出的例外</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>處理了就是 <c>true</c>；其他例外交給錯誤頁</returns>
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!IsClientAbort(exception, httpContext.RequestAborted))
        {
            return ValueTask.FromResult(false);
        }

        logger.LogDebug("讀者在回應前離開，查詢被取消：{Path}", httpContext.Request.Path);
        if (!httpContext.Response.HasStarted)
        {
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        }

        return ValueTask.FromResult(true);
    }

    /// <summary>
    /// 判斷例外是不是讀者離開、查詢被取消造成的
    /// </summary>
    /// <param name="exception">丟出的例外</param>
    /// <param name="requestAborted">請求的 <c>RequestAborted</c></param>
    /// <returns>連線已經中斷，而且例外（或它的內層例外）是資料庫例外或取消時是 <c>true</c></returns>
    public static bool IsClientAbort(Exception exception, CancellationToken requestAborted)
    {
        if (!requestAborted.IsCancellationRequested)
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException or OperationCanceledException)
            {
                return true;
            }
        }

        return false;
    }
}
