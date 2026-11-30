using Involver.Common;

namespace Involver.Services.Monitoring;

/// <summary>
/// Issue #259：從本站頁面連過來（Referer 是本站）卻回 404 的 request，代表網站上有壞掉的連結，
/// 寫一筆 Warning（<see cref="LogEventIds.BrokenInternalLink"/>）。重要事件依路徑各存一筆，不即時警示。
/// </summary>
/// <param name="next">下一個 middleware</param>
/// <param name="logger">記錄器</param>
public sealed class BrokenLinkLoggingMiddleware(RequestDelegate next, ILogger<BrokenLinkLoggingMiddleware> logger)
{
    /// <summary>
    /// 處理 request
    /// </summary>
    /// <param name="context">HTTP 內容</param>
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (IsBrokenInternalLink(context.Request, context.Response.StatusCode, out var refererPath))
        {
            logger.LogWarning(
                LogEventIds.BrokenInternalLink,
                "Broken internal link: {Path} (linked from {RefererPath}).",
                context.Request.Path.Value,
                refererPath);
        }
    }

    /// <summary>
    /// 是否為壞掉的站內連結：GET 或 HEAD、回 404、Referer 是同一個網站，而且不是 API 或爬蟲試探的路徑
    /// </summary>
    /// <param name="request">Request</param>
    /// <param name="statusCode">回應狀態碼</param>
    /// <param name="refererPath">Referer 的路徑（不含查詢字串）</param>
    /// <returns>是否為壞掉的站內連結</returns>
    public static bool IsBrokenInternalLink(HttpRequest request, int statusCode, out string refererPath)
    {
        refererPath = null;

        if (statusCode != StatusCodes.Status404NotFound
            || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            || request.Path.StartsWithSegments("/api")
            || ScannerPaths.IsScannerPath(request.Path))
        {
            return false;
        }

        if (!Uri.TryCreate(request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
            || !string.Equals(referer.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        refererPath = referer.AbsolutePath;
        return true;
    }
}
