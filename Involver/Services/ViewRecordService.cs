using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;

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
public class ViewRecordService(
    ApplicationDbContext context,
    IViewCountService viewCountService,
    TimeProvider timeProvider) : IViewRecordService
{
    /// <summary>
    /// 同一位會員或同一個工作階段在這段時間內重複觀看文章或創作，只算一次
    /// </summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public async Task<bool> RecordAsync(ViewTargetType type, string targetId, string userId, string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return false;
        }

        if (type == ViewTargetType.Profile)
        {
            return await RecordProfileAsync(targetId, cancellationToken);
        }

        if (!int.TryParse(targetId, out var id) || id <= 0)
        {
            return false;
        }

        return type switch
        {
            ViewTargetType.Article => await RecordArticleAsync(id, userId, sessionId, cancellationToken),
            ViewTargetType.Announcement => await RecordAnnouncementAsync(id, cancellationToken),
            ViewTargetType.Novel => await RecordNovelAsync(id, userId, sessionId, cancellationToken),
            ViewTargetType.Episode => await RecordEpisodeAsync(id, cancellationToken),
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
    /// 公告：只累加總觀看數，不寫觀看紀錄（與原本公告頁的行為一致）
    /// </summary>
    private async Task<bool> RecordAnnouncementAsync(int articleId, CancellationToken cancellationToken)
    {
        var visible = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .AnyAsync(a => a.ArticleID == articleId && a.Type == ArticleType.Announcement, cancellationToken);
        if (!visible)
        {
            return false;
        }

        await viewCountService.AddArticleViewAsync(articleId, countDaily: false, cancellationToken);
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
    /// 章節：累加觀看數；還沒發布或不公開的章節不算
    /// </summary>
    private async Task<bool> RecordEpisodeAsync(int episodeId, CancellationToken cancellationToken)
    {
        var visible = await context.Episodes
            .WhereReadable(ContentViewer.Anonymous, timeProvider.GetUtcNow().UtcDateTime)
            .AnyAsync(e => e.EpisodeID == episodeId, cancellationToken);
        if (!visible)
        {
            return false;
        }

        await viewCountService.AddEpisodeViewAsync(episodeId, cancellationToken);
        return true;
    }

    /// <summary>
    /// 個人頁：累加觀看數
    /// </summary>
    private async Task<bool> RecordProfileAsync(string profileId, CancellationToken cancellationToken)
    {
        var exists = await context.Profiles.AnyAsync(p => p.ProfileID == profileId, cancellationToken);
        if (!exists)
        {
            return false;
        }

        await viewCountService.AddProfileViewAsync(profileId, cancellationToken);
        return true;
    }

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
