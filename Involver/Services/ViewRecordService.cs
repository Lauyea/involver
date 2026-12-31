using System.Globalization;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Services;

/// <summary>
/// 觀看的對象類型（前端回報觀看時帶的 contentType）
/// </summary>
public enum ViewTargetType
{
    /// <summary>文章頁（也能打開公告與意見回饋）</summary>
    Article,

    /// <summary>公告頁：只累加總觀看數，不計每日觀看數</summary>
    Announcement,

    /// <summary>創作頁</summary>
    Novel,

    /// <summary>章節頁</summary>
    Episode,

    /// <summary>個人頁</summary>
    Profile,
}

/// <inheritdoc cref="IViewRecordService"/>
/// <param name="context">資料庫</param>
/// <param name="viewCountService">累加觀看數</param>
/// <param name="cache">記住最近看過的章節、個人頁與公告</param>
/// <param name="timeProvider">現在時間</param>
public class ViewRecordService(
    ApplicationDbContext context,
    IViewCountService viewCountService,
    IMemoryCache cache,
    TimeProvider timeProvider) : IViewRecordService
{
    /// <summary>
    /// 同一位會員或同一個工作階段在這段時間內重複觀看同一個對象，只算一次
    /// </summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromHours(1);

    /// <summary>
    /// 「檢查有沒有看過」與「記下看過」要一起完成，同時送出的請求才不會都算進去
    /// </summary>
    private static readonly Lock RecentViewsLock = new();

    /// <inheritdoc />
    public async Task<bool> RecordAsync(ViewTargetType type, string targetId, string userId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return false;
        }

        if (type == ViewTargetType.Profile)
        {
            return await RecordProfileAsync(targetId, userId, sessionId, cancellationToken);
        }

        if (!int.TryParse(targetId, out var id) || id <= 0)
        {
            return false;
        }

        return type switch
        {
            ViewTargetType.Article => await RecordArticleAsync(id, userId, sessionId, cancellationToken),
            ViewTargetType.Announcement => await RecordAnnouncementAsync(id, userId, sessionId, cancellationToken),
            ViewTargetType.Novel => await RecordNovelAsync(id, userId, sessionId, cancellationToken),
            ViewTargetType.Episode => await RecordEpisodeAsync(id, userId, sessionId, cancellationToken),
            _ => false,
        };
    }

    /// <summary>
    /// 文章：寫入觀看紀錄並累加總觀看數與每日觀看數；一小時內看過不重複計算
    /// </summary>
    private async Task<bool> RecordArticleAsync(int articleId, string userId, string sessionId, CancellationToken cancellationToken)
    {
        var visible = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .AnyAsync(a => a.ArticleID == articleId, cancellationToken);
        if (!visible)
        {
            return false;
        }

        return await AddViewWithRecordAsync(
            v => v.ArticleId == articleId,
            new View { ArticleId = articleId },
            ct => viewCountService.AddArticleViewAsync(articleId, cancellationToken: ct),
            userId,
            sessionId,
            cancellationToken);
    }

    /// <summary>
    /// 公告：只累加總觀看數，不寫觀看紀錄（與原本公告頁的行為一致）；一小時內看過不重複計算
    /// </summary>
    private async Task<bool> RecordAnnouncementAsync(int articleId, string userId, string sessionId, CancellationToken cancellationToken)
    {
        var visible = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .AnyAsync(a => a.ArticleID == articleId && a.Type == ArticleType.Announcement, cancellationToken);
        if (!visible)
        {
            return false;
        }

        if (!TryMarkViewed(ViewTargetType.Announcement, articleId.ToString(CultureInfo.InvariantCulture), userId, sessionId))
        {
            return false;
        }

        // 已經記下看過，所以不隨請求取消，讀者離開頁面也算
        await viewCountService.AddArticleViewAsync(articleId, countDaily: false, CancellationToken.None);
        return true;
    }

    /// <summary>
    /// 創作：寫入觀看紀錄並累加總觀看數與每日觀看數；一小時內看過不重複計算
    /// </summary>
    private async Task<bool> RecordNovelAsync(int novelId, string userId, string sessionId, CancellationToken cancellationToken)
    {
        var visible = await context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .AnyAsync(n => n.NovelID == novelId, cancellationToken);
        if (!visible)
        {
            return false;
        }

        return await AddViewWithRecordAsync(
            v => v.NovelId == novelId,
            new View { NovelId = novelId },
            ct => viewCountService.AddNovelViewAsync(novelId, ct),
            userId,
            sessionId,
            cancellationToken);
    }

    /// <summary>
    /// 章節：累加觀看數；還沒發布或不公開的章節不算，一小時內看過不重複計算
    /// </summary>
    private async Task<bool> RecordEpisodeAsync(int episodeId, string userId, string sessionId, CancellationToken cancellationToken)
    {
        var visible = await context.Episodes
            .WhereReadable(ContentViewer.Anonymous, timeProvider.GetUtcNow().UtcDateTime)
            .AnyAsync(e => e.EpisodeID == episodeId, cancellationToken);
        if (!visible)
        {
            return false;
        }

        if (!TryMarkViewed(ViewTargetType.Episode, episodeId.ToString(CultureInfo.InvariantCulture), userId, sessionId))
        {
            return false;
        }

        // 已經記下看過，所以不隨請求取消，讀者離開頁面也算
        await viewCountService.AddEpisodeViewAsync(episodeId, CancellationToken.None);
        return true;
    }

    /// <summary>
    /// 個人頁：累加觀看數；一小時內看過不重複計算
    /// </summary>
    private async Task<bool> RecordProfileAsync(string profileId, string userId, string sessionId, CancellationToken cancellationToken)
    {
        // 資料庫比對不分大小寫，去重要用存的 ID，不用請求送來的寫法
        var storedId = await context.Profiles
            .Where(p => p.ProfileID == profileId)
            .Select(p => p.ProfileID)
            .FirstOrDefaultAsync(cancellationToken);
        if (storedId is null)
        {
            return false;
        }

        if (!TryMarkViewed(ViewTargetType.Profile, storedId, userId, sessionId))
        {
            return false;
        }

        // 已經記下看過，所以不隨請求取消，讀者離開頁面也算
        await viewCountService.AddProfileViewAsync(storedId, CancellationToken.None);
        return true;
    }

    /// <summary>
    /// 記下這位會員與這個工作階段看過這個對象；任一個在 <see cref="RepeatWindow"/> 內已經看過時不更新時間。
    /// 觀看紀錄（<c>Views</c>）只能指向文章或創作，所以章節、個人頁與公告記在記憶體，不多查資料庫；
    /// 網站重新啟動後會忘記，最多多算一次
    /// </summary>
    /// <param name="type">對象類型</param>
    /// <param name="targetId">對象 ID</param>
    /// <param name="userId">會員 ID；未登入時為 null</param>
    /// <param name="sessionId">工作階段 ID</param>
    /// <returns>一小時內沒看過時為 true</returns>
    private bool TryMarkViewed(ViewTargetType type, string targetId, string userId, string sessionId)
    {
        var sessionKey = new RecentViewKey(type, targetId, IsMember: false, sessionId);
        var memberKey = userId is null ? null : new RecentViewKey(type, targetId, IsMember: true, userId);
        var now = timeProvider.GetUtcNow();

        lock (RecentViewsLock)
        {
            if (WasViewedRecently(sessionKey, now) || (memberKey is not null && WasViewedRecently(memberKey, now)))
            {
                return false;
            }

            cache.Set(sessionKey, now, RepeatWindow);
            if (memberKey is not null)
            {
                cache.Set(memberKey, now, RepeatWindow);
            }

            return true;
        }
    }

    /// <summary>
    /// 這個會員或工作階段在 <see cref="RepeatWindow"/> 內有沒有看過
    /// </summary>
    /// <param name="key">對象與觀看者</param>
    /// <param name="now">現在時間</param>
    /// <returns>看過時為 true</returns>
    private bool WasViewedRecently(RecentViewKey key, DateTimeOffset now) =>
        cache.TryGetValue(key, out DateTimeOffset viewedAt) && now - viewedAt < RepeatWindow;

    /// <summary>
    /// 最近看過的紀錄在快取裡的鍵
    /// </summary>
    /// <param name="Type">對象類型</param>
    /// <param name="TargetId">對象 ID</param>
    /// <param name="IsMember"><paramref name="ViewerId"/> 是會員 ID（true）或工作階段 ID（false）</param>
    /// <param name="ViewerId">觀看者</param>
    private sealed record RecentViewKey(ViewTargetType Type, string TargetId, bool IsMember, string ViewerId);

    /// <summary>
    /// 一小時內同一位會員或同一個工作階段沒看過時，寫入觀看紀錄並累加觀看數。
    /// 兩者放在同一個交易，避免只寫入其中一邊
    /// </summary>
    /// <param name="sameTarget">觀看紀錄屬於這個對象的條件</param>
    /// <param name="view">要寫入的觀看紀錄（只填對象）</param>
    /// <param name="addCountAsync">累加觀看數</param>
    /// <param name="userId">會員 ID；未登入時為 null</param>
    /// <param name="sessionId">工作階段 ID（ViewSession cookie）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有計算這次觀看時為 true</returns>
    private async Task<bool> AddViewWithRecordAsync(
        System.Linq.Expressions.Expression<Func<View, bool>> sameTarget,
        View view,
        Func<CancellationToken, Task> addCountAsync,
        string userId,
        string sessionId,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetLocalNow().DateTime;
        var since = now - RepeatWindow;

        var recentViewExists = await context.Views
            .Where(sameTarget)
            .Where(v => (v.UserId != null && v.UserId == userId) || v.SessionId == sessionId)
            .Where(v => v.CreateTime > since)
            .AnyAsync(cancellationToken);
        if (recentViewExists)
        {
            return false;
        }

        view.UserId = userId;
        view.SessionId = sessionId;
        view.CreateTime = now;

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.Views.Add(view);
        await context.SaveChangesAsync(cancellationToken);
        await addCountAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
