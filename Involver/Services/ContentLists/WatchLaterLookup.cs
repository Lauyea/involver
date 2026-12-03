using DataAccess.Data;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.Recommendation;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.ContentLists;

/// <summary>
/// 作品卡片上的「稍後觀看」按鈕要顯示作品是否已經加入（Issue #286）。
/// 一頁有很多張卡片，所以每個請求只查一次，結果留在這個 scoped 物件裡
/// </summary>
/// <param name="context">資料庫內容</param>
public class WatchLaterLookup(ApplicationDbContext context)
{
    private string _profileId;
    private Dictionary<(RecommendationContentType Type, int Id), WatchLaterEntry> _entries;

    /// <summary>
    /// 取得作品在稍後觀看裡的項目
    /// </summary>
    /// <param name="profileId">會員 ID；未登入時為 null</param>
    /// <param name="type">作品類型</param>
    /// <param name="contentId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單與項目 ID；不在稍後觀看或未登入時為 null</returns>
    public async Task<WatchLaterEntry> FindAsync(
        string profileId,
        RecommendationContentType type,
        int contentId,
        CancellationToken cancellationToken = default)
    {
        if (profileId == null)
        {
            return null;
        }

        if (_entries == null || _profileId != profileId)
        {
            var items = await context.ContentListItems
                .Where(i => i.ContentList!.ProfileId == profileId
                    && i.ContentList.Kind == ContentListKind.WatchLater
                    && !i.ContentList.IsDeleted)
                .Select(i => new { i.ContentListId, i.ContentListItemId, i.ArticleId, i.NovelId })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            _entries = items.ToDictionary(
                i => i.NovelId != null
                    ? (RecommendationContentType.Novel, i.NovelId.Value)
                    : (RecommendationContentType.Article, i.ArticleId!.Value),
                i => new WatchLaterEntry(i.ContentListId, i.ContentListItemId));
            _profileId = profileId;
        }

        return _entries.GetValueOrDefault((type, contentId));
    }
}

/// <summary>
/// 作品在稍後觀看裡的位置，給卡片的按鈕移出時使用
/// </summary>
/// <param name="ListId">稍後觀看的清單 ID</param>
/// <param name="ItemId">清單項目 ID</param>
public sealed record WatchLaterEntry(int ListId, int ItemId);
