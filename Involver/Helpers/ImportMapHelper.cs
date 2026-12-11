using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Involver.Helpers;

/// <summary>
/// 產生前端 ES module 使用的 import map，讓瀏覽器不需打包工具即可用套件名稱 import。
/// </summary>
public static class ImportMapHelper
{
    /// <summary>
    /// import map 的對應表：key 為 JS 中 import 的名稱，value 為 wwwroot 底下的實際路徑。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> _imports = new Dictionary<string, string>
    {
        // Vue 使用含模板編譯器的 ESM 版本：元件模板直接寫在 .cshtml 的 HTML 裡，需在瀏覽器編譯
        ["vue"] = "/lib/vue/vue.esm-browser.prod.min.js",
        ["ckeditor5"] = "/lib/ckeditor5/dist/browser/ckeditor5.js",
        ["ckeditor5/translations/zh.js"] = "/lib/ckeditor5/dist/translations/zh.js",
        ["/js/ckeditor-setup.js"] = "/js/ckeditor-setup.js",
        // Chart.js 以 LibMan 鎖定版本；ESM 版本依賴 @kurkle/color
        ["chart.js"] = "/lib/chart.js/dist/chart.js",
        ["@kurkle/color"] = "/lib/kurkle-color/dist/color.esm.js",
        ["/js/charts/chart-theme.js"] = "/js/charts/chart-theme.js",
        // 呼叫站內 API（帶 anti-forgery token）
        ["/js/api-client.js"] = "/js/api-client.js",
        // 賽程表產生器的核心邏輯（版本號讓更新後不會讀到舊快取）
        ["/js/tools/bracket-core.js"] = "/js/tools/bracket-core.js",
        // 排版整理器的整理規則與字數統計
        ["/js/tools/text-formatter-core.js"] = "/js/tools/text-formatter-core.js",
        // 時間軸檢視器：解析與畫面分開，匯出的 HTML 也內嵌同一份
        ["/js/tools/timeline-core.js"] = "/js/tools/timeline-core.js",
        ["/js/tools/timeline-view.js"] = "/js/tools/timeline-view.js",
        // 判定助手的對戰模擬引擎與 Web Worker（Worker 沒有 import map，頁面用 import.meta.resolve 取得帶版本號的網址傳過去）
        ["/js/tools/judge-engine.js"] = "/js/tools/judge-engine.js",
        ["/js/tools/judge-worker.js"] = "/js/tools/judge-worker.js",
        // 判定助手的參數：預設值、範本與參數檔的匯出、匯入檢查
        ["/js/tools/judge-settings.js"] = "/js/tools/judge-settings.js",
    };

    /// <summary>
    /// 依目前的請求建立 import map：靜態資源清單取自頁面端點的 metadata（<c>MapRazorPages().WithStaticAssets()</c> 加上的）。
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <param name="fileVersionProvider">ASP.NET Core 的檔案版本提供者，找不到指紋網址時使用</param>
    /// <returns>可傳給 <c>&lt;script type="importmap" asp-importmap="..."&gt;</c> 的 import map</returns>
    public static ImportMapDefinition Create(HttpContext httpContext, IFileVersionProvider fileVersionProvider)
    {
        var assets = httpContext.GetEndpoint()?.Metadata.GetMetadata<ResourceAssetCollection>();
        return Create(assets, fileVersionProvider, httpContext.Request.PathBase);
    }

    /// <summary>
    /// 建立 import map，路徑改成內容指紋的網址，確保檔案更新後瀏覽器會重新下載。
    /// </summary>
    /// <remarks>
    /// 指紋網址（例如 <c>/lib/vue/vue.esm-browser.prod.min.abc123.js</c>）由 <c>MapStaticAssets</c> 以 immutable 長效快取回應，
    /// 瀏覽器之後不必再回伺服器確認；沒有指紋的檔案退回 <c>?v=hash</c>，只會拿到 no-cache。
    /// </remarks>
    /// <param name="assets">目前頁面端點的靜態資源清單（<c>WithStaticAssets</c> 加上的 metadata），沒有時為 null</param>
    /// <param name="fileVersionProvider">ASP.NET Core 的檔案版本提供者，找不到指紋網址時使用</param>
    /// <param name="pathBase">目前請求的 PathBase</param>
    /// <returns>可傳給 <c>&lt;script type="importmap" asp-importmap="..."&gt;</c> 的 import map</returns>
    public static ImportMapDefinition Create(ResourceAssetCollection assets, IFileVersionProvider fileVersionProvider, PathString pathBase)
    {
        var imports = _imports.ToDictionary(
            entry => entry.Key,
            entry => ResolveUrl(entry.Value, assets, fileVersionProvider, pathBase));

        return new ImportMapDefinition(imports, scopes: null, integrity: null);
    }

    /// <summary>
    /// 取得 wwwroot 路徑對應的網址：有指紋網址就用指紋網址，否則加上 <c>?v=hash</c>
    /// </summary>
    /// <param name="path">wwwroot 底下的路徑，以 / 開頭</param>
    /// <param name="assets">靜態資源清單，沒有時為 null</param>
    /// <param name="fileVersionProvider">ASP.NET Core 的檔案版本提供者</param>
    /// <param name="pathBase">目前請求的 PathBase</param>
    /// <returns>瀏覽器要載入的網址</returns>
    private static string ResolveUrl(string path, ResourceAssetCollection assets, IFileVersionProvider fileVersionProvider, PathString pathBase)
    {
        // ResourceAssetCollection 的 key 是不含開頭 / 的路徑；找不到時會原樣回傳 key
        var key = path.TrimStart('/');
        var url = assets?[key];
        if (url is not null && url != key)
        {
            return $"{pathBase}/{url.TrimStart('/')}";
        }

        return fileVersionProvider.AddFileVersionToPath(pathBase, path);
    }
}
