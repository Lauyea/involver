using Involver.Services.Monitoring;

namespace Involver.Common;

/// <summary>
/// 網址沒有對應的頁面時顯示 404 頁，網址列維持原本的網址
/// </summary>
public static class NotFoundPageExtensions
{
    /// <summary>
    /// 404 頁的路徑
    /// </summary>
    public const string PagePath = "/NotFound";

    /// <summary>
    /// 回應是 404 而且沒有內容時，改用 <see cref="PagePath"/> 產生畫面。要放在 <c>UseRouting</c> 之前
    /// </summary>
    /// <param name="app">應用程式</param>
    /// <returns>同一個應用程式</returns>
    public static IApplicationBuilder UseNotFoundPage(this IApplicationBuilder app)
    {
        return app.UseWhen(
            context => IsBrowserNavigation(context.Request),
            branch => branch.UseStatusCodePagesWithReExecute(PagePath));
    }

    /// <summary>
    /// 是否為使用者用瀏覽器打開的頁面
    /// </summary>
    /// <remarks>
    /// 瀏覽器打開頁面時會送 <c>Sec-Fetch-Dest: document</c>；圖片、腳本、fetch 是別的值，多數爬蟲不送。
    /// 沒有對應頁面的網址多半是爬蟲在試，那些請求照樣只回狀態碼，不多花時間產生畫面。
    /// </remarks>
    /// <param name="request">Request</param>
    /// <returns>是否要顯示 404 頁</returns>
    public static bool IsBrowserNavigation(HttpRequest request)
    {
        return HttpMethods.IsGet(request.Method)
            && string.Equals(request.Headers["Sec-Fetch-Dest"], "document", StringComparison.OrdinalIgnoreCase)
            && !request.Path.StartsWithSegments("/api")
            && !ScannerPaths.IsScannerOrSecretProbePath(request.Path);
    }
}
