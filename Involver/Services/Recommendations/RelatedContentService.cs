using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Microsoft.EntityFrameworkCore;


namespace Involver.Services.Recommendations;

/// <summary>
/// 作品詳細頁的推薦創作。讀推薦排程預先算好的 <see cref="RelatedContent"/>，不在請求時計算；
/// 排程還沒算到的作品（剛發布、剛加上標籤）或可以顯示的不夠時，用相同標籤的作品補滿。
/// </summary>
public interface IRelatedContentService
{
    /// <summary>
    /// 某部小說的相似作品，排除已刪除、封鎖的作品
    /// </summary>
    /// <param name="novelId">來源作品</param>
    /// <param name="count">筆數</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>依排名排序的作品</returns>
    Task<List<Novel>> GetRelatedNovelsAsync(int novelId, int count = RelatedContentService.DetailsCount, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
public class RelatedContentService(ApplicationDbContext context) : IRelatedContentService
{
    /// <summary>
    /// 作品詳細頁顯示的筆數
    /// </summary>
    public const int DetailsCount = 5;

    /// <inheritdoc />
    public async Task<List<Novel>> GetRelatedNovelsAsync(int novelId, int count = DetailsCount, CancellationToken cancellationToken = default)
    {
        if (count <= 0)
        {
            return [];
        }

        var rankedIds = await context.RelatedContents
            .Where(r => r.ContentType == RecommendationContentType.Novel && r.ContentId == novelId)
            .OrderBy(r => r.Rank)
            .Select(r => r.RelatedContentId)
            .ToListAsync(cancellationToken);

        // 排程每小時算一次，這段時間內被刪除或封鎖的作品不顯示
        var visible = await context.Novels
            .Where(n => rankedIds.Contains(n.NovelID) && n.NovelID != novelId)
            .Where(n => !n.Block && !n.IsDeleted)
            .AsNoTracking()
            .ToDictionaryAsync(n => n.NovelID, cancellationToken);

        var result = rankedIds
            .Where(visible.ContainsKey)
            .Select(id => visible[id])
            .Take(count)
            .ToList();

        if (result.Count < count)
        {
            result.AddRange(await GetSameTagNovelsAsync(novelId, result.Select(n => n.NovelID).ToList(), count - result.Count, cancellationToken));
        }

        return result;
    }

    /// <summary>
    /// 補位：有任一個相同的正式標籤（含分類）的作品，依總觀看數排序；作品沒有正式標籤時不限標籤。
    /// 和排程一樣，排除作品本身、同系列、直接的前作與續作（系列區塊已經列出），以及沒有已發布章節的作品
    /// </summary>
    private async Task<List<Novel>> GetSameTagNovelsAsync(int novelId, List<int> excludeIds, int count, CancellationToken cancellationToken)
    {
        var source = await context.Novels
            .Where(n => n.NovelID == novelId)
            .Select(n => new
            {
                n.SeriesId,
                n.PrequelNovelId,
                TagIds = n.Tags!.Where(t => t.Status == TagStatus.Approved).Select(t => t.TagId).ToList(),
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (source == null)
        {
            return [];
        }

        var nowUtc = DateTime.UtcNow;
        var query = context.Novels
            .Where(n => n.NovelID != novelId && !excludeIds.Contains(n.NovelID))
            .Where(n => n.PrequelNovelId != novelId && n.NovelID != source.PrequelNovelId)
            .Where(n => !n.Block && !n.IsDeleted)
            .Where(n => n.Episodes!.Any(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc)));

        if (source.SeriesId is { } seriesId)
        {
            query = query.Where(n => n.SeriesId != seriesId);
        }

        if (source.TagIds.Count > 0)
        {
            query = query.Where(n => n.Tags!.Any(t => t.Status == TagStatus.Approved && source.TagIds.Contains(t.TagId)));
        }

        return await query
            .OrderByDescending(n => n.TotalViews)
            .ThenByDescending(n => n.UpdateTime)
            .ThenByDescending(n => n.NovelID)
            .Take(count)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }
}
