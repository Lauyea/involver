using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Services.Sitemap;

/// <summary>
/// 從資料庫列出未登入訪客看得到的頁面，供 /sitemap.xml 使用
/// </summary>
/// <remarks>
/// 排除已刪除、被封鎖、排定中尚未發布的內容，以及付費限定創作的最新章節（<see cref="DataAccess.Models.NovelModel.Novel.PrimeRead"/>）。
/// 意見回饋不收錄：內容是給站方的回報，不是給搜尋引擎的頁面。
/// </remarks>
public class SitemapService(ApplicationDbContext context, IMemoryCache cache) : ISitemapService
{
    /// <summary>
    /// 快取的鍵
    /// </summary>
    public const string CacheKey = "sitemap:entries";

    /// <summary>
    /// 快取時間。排定的章節到時間後，最晚這麼久會出現在 sitemap
    /// </summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromHours(1);

    /// <summary>
    /// 不需要查資料庫的公開頁面
    /// </summary>
    private static readonly string[] StaticPaths =
    [
        "/",
        $"/{Parameters.Novels}",
        $"/{Parameters.Articles}",
        $"/{Parameters.Announcements}",
    ];

    /// <inheritdoc />
    public async Task<IReadOnlyList<SitemapEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out IReadOnlyList<SitemapEntry> cached))
        {
            return cached;
        }

        var entries = await BuildEntriesAsync(DateTime.UtcNow, cancellationToken);
        cache.Set(CacheKey, entries, CacheDuration);
        return entries;
    }

    /// <summary>
    /// 查詢資料庫，列出指定時間點的公開頁面（不經過快取）
    /// </summary>
    /// <param name="nowUtc">現在時間（UTC），用來判斷排定的章節是否已發布</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>依固定順序排列的網址</returns>
    public async Task<IReadOnlyList<SitemapEntry>> BuildEntriesAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var entries = new List<SitemapEntry>();
        entries.AddRange(StaticPaths.Select(path => new SitemapEntry(path, null)));

        var novels = await context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .OrderBy(n => n.NovelID)
            .Select(n => new { n.NovelID, n.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        entries.AddRange(novels.Select(n => new SitemapEntry($"/{Parameters.Novels}/Details/{n.NovelID}", n.UpdateTime)));

        var publishedEpisodes = context.Episodes
            .WherePublished(nowUtc)
            .Where(e => !e.IsDeleted);
        var episodes = await publishedEpisodes
            .WhereNovelReadable(e => e.Novel!, ContentViewer.Anonymous)
            // 付費限定的創作：最新一章只有付費會員能讀，不給搜尋引擎
            .Where(e => !e.Novel!.PrimeRead || publishedEpisodes.Any(later => later.NovelID == e.NovelID && later.EpisodeID > e.EpisodeID))
            .OrderBy(e => e.EpisodeID)
            .Select(e => new { e.EpisodeID, e.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        entries.AddRange(episodes.Select(e => new SitemapEntry($"/{Parameters.Episodes}/Details?id={e.EpisodeID}", e.UpdateTime)));

        var articles = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => a.Type == ArticleType.General || a.Type == ArticleType.Announcement)
            .OrderBy(a => a.ArticleID)
            .Select(a => new { a.ArticleID, a.Type, a.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        entries.AddRange(articles
            .Where(a => a.Type == ArticleType.General)
            .Select(a => new SitemapEntry($"/{Parameters.Articles}/Details?id={a.ArticleID}", a.UpdateTime)));
        entries.AddRange(articles
            .Where(a => a.Type == ArticleType.Announcement)
            .Select(a => new SitemapEntry($"/{Parameters.Announcements}/Details?id={a.ArticleID}", a.UpdateTime)));

        // 系列頁只列出有公開作品的系列，空的系列頁對搜尋引擎沒有內容
        var series = await context.Series
            .Where(s => !s.IsDeleted)
            .Where(s => s.Novels!.Any(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public) || s.Articles!.Any(a => !a.IsDeleted && !a.Block))
            .OrderBy(s => s.SeriesId)
            .Select(s => new { s.SeriesId, s.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        entries.AddRange(series.Select(s => new SitemapEntry($"/Series/{s.SeriesId}", s.UpdateTime)));

        return entries;
    }
}
