using Involver.Services.Sitemap;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 給搜尋引擎的 sitemap（/sitemap.xml）。robots.txt 有指向這裡
/// </summary>
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class SitemapController(ISitemapService sitemapService, IConfiguration configuration) : ControllerBase
{
    /// <summary>
    /// 設定根網址的設定名稱；沒有設定時用 request 的網址
    /// </summary>
    public const string BaseUrlConfigKey = "Sitemap:BaseUrl";

    /// <summary>
    /// 回應快取的秒數（1 小時），與 <see cref="SitemapService.CacheDuration"/> 一致
    /// </summary>
    private const int CacheSeconds = 3600;

    private const string XmlContentType = "application/xml; charset=utf-8";

    /// <summary>
    /// sitemap 入口：網址不超過 50,000 個時是 sitemap，超過時是 sitemap index
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>XML</returns>
    [HttpGet("/sitemap.xml")]
    [HttpHead("/sitemap.xml")]
    [ResponseCache(Duration = CacheSeconds, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> GetSitemapAsync(CancellationToken cancellationToken)
    {
        var entries = await sitemapService.GetEntriesAsync(cancellationToken);
        return File(SitemapXml.BuildRoot(GetBaseUrl(), entries), XmlContentType);
    }

    /// <summary>
    /// 網址超過 50,000 個時，sitemap index 列出的各分頁
    /// </summary>
    /// <param name="page">頁碼，從 1 開始</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>XML；頁碼超出範圍時 404</returns>
    [HttpGet("/sitemap-{page:int}.xml")]
    [HttpHead("/sitemap-{page:int}.xml")]
    [ResponseCache(Duration = CacheSeconds, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> GetSitemapPageAsync(int page, CancellationToken cancellationToken)
    {
        var entries = await sitemapService.GetEntriesAsync(cancellationToken);
        var content = SitemapXml.BuildPage(GetBaseUrl(), entries, page);
        return content == null ? NotFound() : File(content, XmlContentType);
    }

    /// <summary>
    /// sitemap 裡的網址要用的根網址
    /// </summary>
    private string GetBaseUrl() => SitemapXml.ResolveBaseUrl(configuration[BaseUrlConfigKey], Request);
}
