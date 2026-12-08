using Involver.Controllers;
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Services.Sitemap;

using Microsoft.AspNetCore.Mvc;

namespace Involver.Views.Shared.Components.PageMeta;

/// <summary>
/// Issue #297：在 Layout 的 &lt;head&gt; 輸出 description、canonical、robots、Open Graph 與 Twitter Card。
/// 頁面的 Model 實作 <see cref="IHasPageMeta"/> 時用它提供的值，否則用網站預設值
/// </summary>
public class PageMetaViewComponent(IConfiguration configuration) : ViewComponent
{
    /// <summary>
    /// 輸出目前頁面的 meta 標籤
    /// </summary>
    /// <returns>meta 標籤</returns>
    public IViewComponentResult Invoke()
    {
        var meta = (ViewContext.ViewData.Model as IHasPageMeta)?.PageMeta;
        var pageTitle = ViewContext.ViewData["Title"] as string;

        // 根網址與 sitemap 一致：有設定 Sitemap:BaseUrl 時用設定值，否則依 request（App Service 終止 TLS 時仍是 https）
        var baseUrl = SitemapXml.ResolveBaseUrl(configuration[SitemapController.BaseUrlConfigKey], Request);

        return View(PageMetaBuilder.Resolve(meta, pageTitle, baseUrl, Request.Path, Request.QueryString));
    }
}
