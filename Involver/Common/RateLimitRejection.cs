using System.Globalization;
using System.Threading.RateLimiting;

using Involver.Services.Monitoring;

using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Common;

/// <summary>
/// 超過限流（HTTP 429）時的回應：帶上 <c>Retry-After</c>、記錄 Log（爬蟲試探的路徑不記），並附上看得懂的說明。
/// </summary>
public static class RateLimitRejection
{
    /// <summary>
    /// 同一個 IP 在這段時間內只記一次 Log。爬蟲狂打時每個請求都記的話，會吃滿 App Insights 每天的收集上限
    /// </summary>
    public static readonly TimeSpan LogInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 設成 <c>RateLimiterOptions.OnRejected</c>
    /// </summary>
    /// <param name="context">被拒絕的請求與 lease</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>非同步作業</returns>
    public static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;

        TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : null;
        if (retryAfter is { } delay)
        {
            httpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        // 爬蟲試探的路徑（.env、wp-login.php 等）被擋是預期的，不記；先判斷才不會占掉這個 IP 一分鐘一次的記錄
        if (!ScannerPaths.IsScannerOrSecretProbePath(httpContext.Request.Path) && ShouldLog(httpContext))
        {
            httpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Involver.RateLimiting")
                .LogWarning(LogEventIds.RateLimitExceeded, "Rate limit exceeded: {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        // API 用和其他失敗相同的 { error }，前端可以直接顯示；頁面與表單送出給純文字
        if (httpContext.Request.Path.StartsWithSegments("/api"))
        {
            await httpContext.Response.WriteAsJsonAsync(new { error = BuildMessage(retryAfter) }, cancellationToken);
            return;
        }

        httpContext.Response.ContentType = "text/plain; charset=utf-8";
        await httpContext.Response.WriteAsync(BuildMessage(retryAfter), cancellationToken);
    }

    /// <summary>
    /// 給使用者看的訊息。固定時間窗的 RetryAfter 是整個時間窗的長度，不是剩下的時間，所以只能說「最晚」
    /// </summary>
    /// <param name="retryAfter">最晚多久之後可以再試；不知道時是 null</param>
    /// <returns>訊息</returns>
    public static string BuildMessage(TimeSpan? retryAfter)
    {
        return retryAfter switch
        {
            null => "操作太頻繁，請稍後再試。",
            { TotalSeconds: < 60 } seconds => $"操作太頻繁，最晚 {Math.Ceiling(seconds.TotalSeconds)} 秒後可以再試。",
            { TotalHours: >= 2 } hours => $"操作太頻繁，最晚 {Math.Ceiling(hours.TotalHours)} 小時後可以再試。",
            { } minutes => $"操作太頻繁，最晚 {Math.Ceiling(minutes.TotalMinutes)} 分鐘後可以再試。",
        };
    }

    /// <summary>
    /// 這個 IP 在 <see cref="LogInterval"/> 內是否第一次被拒絕
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <returns>是否要記錄 Log</returns>
    private static bool ShouldLog(HttpContext httpContext)
    {
        var cache = httpContext.RequestServices.GetService<IMemoryCache>();
        if (cache is null)
        {
            return true;
        }

        var key = $"rate-limit-logged:{AnonymousRateLimiter.GetClientKey(httpContext)}";
        if (cache.TryGetValue(key, out _))
        {
            return false;
        }

        cache.Set(key, true, LogInterval);
        return true;
    }
}
