namespace Involver.Services.Sitemap;

/// <summary>
/// 列出 sitemap 要收錄的公開頁面
/// </summary>
public interface ISitemapService
{
    /// <summary>
    /// 取得所有公開頁面的網址。結果會快取一段時間，避免爬蟲反覆查詢資料庫
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>依固定順序排列的網址：固定頁面、創作、章節、文章、公告、系列</returns>
    Task<IReadOnlyList<SitemapEntry>> GetEntriesAsync(CancellationToken cancellationToken = default);
}
