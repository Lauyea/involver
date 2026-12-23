using System.Text.RegularExpressions;

using Involver.Common;

namespace Involver.Services.Monitoring;

/// <summary>
/// Issue #259：從本站頁面連過來（Referer 是本站）卻回 404 的 request，代表網站上有壞掉的連結，
/// 寫一筆 Warning（<see cref="LogEventIds.BrokenInternalLink"/>）。重要事件依路徑各存一筆，不即時警示。
/// </summary>
/// <remarks>
/// 實作 <see cref="IMiddleware"/>（由 DI 建立），要在 services 註冊。
/// </remarks>
/// <param name="logger">記錄器</param>
public sealed partial class BrokenLinkLoggingMiddleware(ILogger<BrokenLinkLoggingMiddleware> logger) : IMiddleware
{
    /// <inheritdoc />
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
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
    /// 路徑最後一段是這些值時，是爬蟲把 JS 或屬性裡的 null／undefined／true／false 當成相對網址抓，不是頁面上的連結
    /// </summary>
    private static readonly string[] JsLiteralSegments = ["null", "undefined", "true", "false"];

    /// <summary>
    /// 只會由瀏覽器當成子資源（script、style、font）載入的副檔名，使用者不會直接開啟
    /// </summary>
    private static readonly string[] SubresourceExtensions = [".js", ".mjs", ".css", ".woff", ".woff2", ".ttf", ".otf", ".eot"];

    /// <summary>
    /// Source map 的副檔名
    /// </summary>
    private const string SourceMapExtension = ".map";

    /// <summary>
    /// 是否為壞掉的站內連結：GET 或 HEAD、回 404、Referer 是同一個網站，而且不是 API 或爬蟲試探的路徑
    /// </summary>
    /// <remarks>
    /// 以下是爬蟲的行為，頁面上不會有這種連結，不記錄：
    /// <list type="bullet">
    /// <item>請求 Referer 頁面本身或它的上層路徑（例如從 /Novels/Details/6 試 /Novels/Details、從 /Follows/Followers 試 /Follows/）</item>
    /// <item>最後一段是 null、undefined、true 或 false（例如 /null、/Episodes/null、/Novels/Details/true）</item>
    /// <item>帶指紋的靜態檔（例如 /js/site.fo8bhc9vz4.js）：頁面上一定是這次部署的指紋，舊指紋是拿部署前的 HTML 來抓</item>
    /// <item>
    /// 請求 JS、CSS 或字型，但沒有瀏覽器載入子資源時的 <c>Sec-Fetch-Dest</c>（例如把 CDN 樣式表裡的 <c>../webfonts/</c>
    /// 用頁面網址解析成 /webfonts/…，或把 import map 的模組名稱 chart.js 當成 /chart.js）
    /// </item>
    /// <item>
    /// Source map（.map）：發佈時刻意排除（見 Involver.csproj），一定是 404。只有開發者工具與掃描器會抓，
    /// 而且檔名帶指紋，JS 或 CSS 改過就會多出新路徑，逐漸占滿未處理壞連結的上限
    /// </item>
    /// </list>
    /// </remarks>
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
            || ScannerPaths.IsScannerOrSecretProbePath(request.Path)
            || EndsWithJsLiteral(request.Path)
            || IsFingerprintedAsset(request.Path)
            || request.Path.Value?.EndsWith(SourceMapExtension, StringComparison.OrdinalIgnoreCase) == true
            || IsSubresourceWithoutBrowserFetch(request))
        {
            return false;
        }

        if (!Uri.TryCreate(request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
            || !string.Equals(referer.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
            || IsSelfOrAncestor(request.Path, Uri.UnescapeDataString(referer.AbsolutePath)))
        {
            return false;
        }

        refererPath = referer.AbsolutePath;
        return true;
    }

    /// <summary>
    /// 路徑最後一段是否為 JS 的 null 或 undefined
    /// </summary>
    /// <param name="path">Request 路徑</param>
    private static bool EndsWithJsLiteral(PathString path)
    {
        var value = path.Value?.TrimEnd('/');
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var lastSegment = value[(value.LastIndexOf('/') + 1)..];
        return JsLiteralSegments.Contains(lastSegment, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 是否為 JS、CSS 或字型，卻不是瀏覽器載入子資源的請求
    /// </summary>
    /// <remarks>
    /// 瀏覽器載入 <c>&lt;script&gt;</c>、樣式表或字型時會送 <c>Sec-Fetch-Dest: script</c>、<c>style</c> 或 <c>font</c>。
    /// 沒有這個標頭，或是 <c>document</c>（當成頁面開啟），代表不是頁面真的載入這個檔案；
    /// 頁面上真的壞掉的資源連結，真人的瀏覽器載入時一樣會被記錄。
    /// </remarks>
    /// <param name="request">Request</param>
    private static bool IsSubresourceWithoutBrowserFetch(HttpRequest request)
    {
        var path = request.Path.Value;
        if (string.IsNullOrEmpty(path)
            || !SubresourceExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var fetchDest = request.Headers["Sec-Fetch-Dest"].ToString();
        return string.IsNullOrEmpty(fetchDest)
            || string.Equals(fetchDest, "document", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 請求路徑是否為 Referer 頁面本身或它的上層路徑
    /// </summary>
    /// <param name="path">Request 路徑</param>
    /// <param name="refererPath">Referer 的路徑（已解碼，和 Request.Path 一樣）</param>
    /// <remarks>
    /// 頁面上真的有連到上層路徑的壞連結（例如麵包屑）時也會被忽略；
    /// 這類連結很少見，而爬蟲試探上層路徑很常見，所以接受這個取捨。
    /// </remarks>
    private static bool IsSelfOrAncestor(PathString path, string refererPath)
    {
        var trimmed = path.Value?.TrimEnd('/');

        // 首頁不會 404；空字串的 StartsWithSegments 一律成立，要排除
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        return new PathString(refererPath).StartsWithSegments(new PathString(trimmed), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 是否為帶指紋的靜態檔名（例如 site.fo8bhc9vz4.js）
    /// </summary>
    /// <remarks>
    /// 頁面輸出的一定是這次部署的指紋。舊指紋 404，代表爬蟲或瀏覽器拿著部署前存下的 HTML 來抓，
    /// 不是現在頁面上的壞連結（例如 meta-webindexer 在部署後用舊的 /Articles 抓上一版的 site.js）。
    /// </remarks>
    /// <param name="path">Request 路徑</param>
    private static bool IsFingerprintedAsset(PathString path)
    {
        return !string.IsNullOrEmpty(path.Value) && FingerprintedAssetRegex().IsMatch(path.Value);
    }

    /// <summary>
    /// MapStaticAssets 的指紋：檔名與副檔名之間的 10 碼小寫英數
    /// </summary>
    [GeneratedRegex(@"\.[a-z0-9]{10}\.[a-z0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FingerprintedAssetRegex();
}
