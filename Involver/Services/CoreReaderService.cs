using DataAccess.Data;
using DataAccess.Models;

using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 系列的核心讀者（Issue #340）：候選名單只給作者看，作者勾選後直接成為核心讀者並通知本人；
/// 也提供「某讀者是不是某系列的核心讀者」的查詢，給留言標記、「我的參與」與眾籌提案（#339）使用
/// </summary>
public interface ICoreReaderService
{
    /// <summary>
    /// 讀者是不是系列的核心讀者（#339 的眾籌提案與角色投稿用這個判斷資格）
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="profileId">讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>是核心讀者，而且系列沒有被刪除</returns>
    Task<bool> IsCoreReaderAsync(int seriesId, string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 從一群讀者中找出系列的核心讀者（留言列表一次查一頁的留言者）
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="profileIds">讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>是核心讀者的讀者 ID</returns>
    Task<HashSet<string>> FilterCoreReadersAsync(int seriesId, IReadOnlyCollection<string> profileIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 留言與回覆旁核心讀者標記的文字，例如「《北方王國》的核心讀者」
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>標記文字；系列不存在或已刪除時為 null</returns>
    Task<string> GetLabelAsync(int seriesId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 評論所在作品（文章、小說或章節所屬的小說）的系列，給評論底下的回覆標示核心讀者
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列 ID；評論不存在或作品不在系列裡時為 null</returns>
    Task<int?> GetSeriesIdOfCommentAsync(int commentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 讀者是核心讀者的系列（不含已刪除的系列），依成為核心讀者的時間由新到舊
    /// </summary>
    /// <param name="profileId">讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列</returns>
    Task<List<CoreReaderSeries>> GetSeriesOfReaderAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者的核心讀者管理頁：目前的核心讀者與候選名單
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="sort">候選名單的排序指標</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面資料；不是自己的系列或系列已刪除時為 null</returns>
    Task<CoreReaderPageData> GetPageAsync(string ownerId, int seriesId, CoreReaderSort sort, CancellationToken cancellationToken = default);

    /// <summary>
    /// 把勾選的候選讀者設為核心讀者並通知本人。不在候選名單（沒有達到任何門檻）、已經是核心讀者或作者本人會略過
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="profileIds">勾選的讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新增的人數；不是自己的系列時為 null</returns>
    Task<int?> AddAsync(string ownerId, int seriesId, IReadOnlyCollection<string> profileIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤銷核心讀者並用溫和的說法通知本人。已送出、還沒處理的投稿與提案不受影響
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="profileId">要撤銷的讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有撤銷時為 true；不是自己的系列或讀者不是核心讀者時為 false</returns>
    Task<bool> RemoveAsync(string ownerId, int seriesId, string profileId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="notificationSetter">通知</param>
public class CoreReaderService(ApplicationDbContext context, INotificationSetter notificationSetter) : ICoreReaderService
{
    /// <inheritdoc />
    public Task<bool> IsCoreReaderAsync(int seriesId, string profileId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(profileId))
        {
            return Task.FromResult(false);
        }

        return context.CoreReaders
            .AnyAsync(c => c.SeriesId == seriesId && c.ProfileId == profileId && !c.Series!.IsDeleted, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<HashSet<string>> FilterCoreReadersAsync(int seriesId, IReadOnlyCollection<string> profileIds, CancellationToken cancellationToken = default)
    {
        if (profileIds.Count == 0)
        {
            return [];
        }

        var ids = await context.CoreReaders
            .Where(c => c.SeriesId == seriesId && profileIds.Contains(c.ProfileId) && !c.Series!.IsDeleted)
            .Select(c => c.ProfileId)
            .ToListAsync(cancellationToken);

        return [.. ids];
    }

    /// <inheritdoc />
    public async Task<string> GetLabelAsync(int seriesId, CancellationToken cancellationToken = default)
    {
        var title = await context.Series
            .Where(s => s.SeriesId == seriesId && !s.IsDeleted)
            .Select(s => s.Title)
            .FirstOrDefaultAsync(cancellationToken);

        return title == null ? null : $"《{title}》的核心讀者";
    }

    /// <inheritdoc />
    public Task<int?> GetSeriesIdOfCommentAsync(int commentId, CancellationToken cancellationToken = default)
    {
        return context.Comments
            .Where(c => c.CommentID == commentId)
            .Select(c => c.ArticleID != null
                ? c.Article!.SeriesId
                : c.NovelID != null
                    ? c.Novel!.SeriesId
                    : c.EpisodeID != null
                        ? c.Episode!.Novel!.SeriesId
                        : null)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<List<CoreReaderSeries>> GetSeriesOfReaderAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        return await context.CoreReaders
            .Where(c => c.ProfileId == profileId && !c.Series!.IsDeleted)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new CoreReaderSeries(c.SeriesId, c.Series!.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CoreReaderPageData> GetPageAsync(string ownerId, int seriesId, CoreReaderSort sort, CancellationToken cancellationToken = default)
    {
        var series = await FindOwnedSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return null;
        }

        var memberRows = await context.CoreReaders
            .Where(c => c.SeriesId == seriesId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new { c.ProfileId, c.CreatedAt, c.Profile!.UserName })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var metrics = await GetMetricsAsync(seriesId, ownerId, cancellationToken);
        var memberIds = memberRows.Select(m => m.ProfileId).ToHashSet();

        var members = memberRows
            .Select(m => new CoreReaderMember(
                m.ProfileId,
                m.UserName,
                m.CreatedAt,
                metrics.GetValueOrDefault(m.ProfileId) ?? new CoreReaderMetrics(m.ProfileId, m.UserName, 0, 0, 0, 0)))
            .ToList();

        var candidates = Sort(metrics.Values.Where(m => m.MeetsAnyThreshold && !memberIds.Contains(m.ProfileId)), sort);

        return new CoreReaderPageData(series.SeriesId, series.Title, members, candidates);
    }

    /// <inheritdoc />
    public async Task<int?> AddAsync(string ownerId, int seriesId, IReadOnlyCollection<string> profileIds, CancellationToken cancellationToken = default)
    {
        var series = await FindOwnedSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return null;
        }

        var requested = profileIds.Where(id => !string.IsNullOrEmpty(id)).ToHashSet();
        if (requested.Count == 0)
        {
            return 0;
        }

        // 只接受候選名單上的人，避免改寫表單把任何人設為核心讀者
        var metrics = await GetMetricsAsync(seriesId, ownerId, cancellationToken);
        var existing = await FilterCoreReadersAsync(seriesId, requested, cancellationToken);
        var accepted = requested
            .Where(id => !existing.Contains(id)
                && metrics.TryGetValue(id, out var m)
                && m.MeetsAnyThreshold)
            .ToList();

        var nowUtc = DateTime.UtcNow;
        foreach (var id in accepted)
        {
            context.CoreReaders.Add(new CoreReader { SeriesId = seriesId, ProfileId = id, CreatedAt = nowUtc });
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 重複送出時，另一個請求已經新增並通知過了（唯一索引擋下重複的列）
            context.ChangeTracker.Clear();
            return 0;
        }

        foreach (var id in accepted)
        {
            await notificationSetter.ForCoreReaderAddedAsync(id, ownerId, seriesId, series.Title, cancellationToken);
        }

        return accepted.Count;
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(string ownerId, int seriesId, string profileId, CancellationToken cancellationToken = default)
    {
        var series = await FindOwnedSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null || string.IsNullOrEmpty(profileId))
        {
            return false;
        }

        var removed = await context.CoreReaders
            .Where(c => c.SeriesId == seriesId && c.ProfileId == profileId)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed == 0)
        {
            return false;
        }

        await notificationSetter.ForCoreReaderRemovedAsync(profileId, seriesId, series.Title, cancellationToken);
        return true;
    }

    /// <summary>
    /// 依指標排序候選名單，同分時依名稱
    /// </summary>
    /// <param name="candidates">候選讀者</param>
    /// <param name="sort">排序指標</param>
    /// <returns>排序後的名單</returns>
    public static List<CoreReaderMetrics> Sort(IEnumerable<CoreReaderMetrics> candidates, CoreReaderSort sort)
    {
        var ordered = sort switch
        {
            CoreReaderSort.Comments => candidates.OrderByDescending(m => m.Comments),
            CoreReaderSort.FollowDays => candidates.OrderByDescending(m => m.FollowDays),
            CoreReaderSort.Involving => candidates.OrderByDescending(m => m.Involving),
            _ => candidates.OrderByDescending(m => m.Votes),
        };

        return [.. ordered.ThenBy(m => m.UserName, StringComparer.Ordinal)];
    }

    /// <summary>
    /// 作者自己的、沒有刪除的系列
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列；不是自己的系列時為 null</returns>
    private Task<Series> FindOwnedSeriesAsync(string ownerId, int seriesId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return Task.FromResult<Series>(null);
        }

        return context.Series
            .Where(s => s.SeriesId == seriesId && s.ProfileId == ownerId && !s.IsDeleted)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// 每位讀者在系列裡的投票、評論、追蹤與 Involve。只算沒有刪除的作品，不含作者本人與被停權的讀者
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="ownerId">系列的作者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>讀者 ID 對應的指標；完全沒有參與的讀者不在裡面</returns>
    private async Task<Dictionary<string, CoreReaderMetrics>> GetMetricsAsync(int seriesId, string ownerId, CancellationToken cancellationToken)
    {
        var votes = await context.Votes
            .Where(v => v.RevokedAt == null && v.OwnerID != null
                && ((v.NormalOptionID != null && v.NormalOption!.Voting!.Episode!.Novel!.SeriesId == seriesId && !v.NormalOption.Voting.Episode.Novel.IsDeleted)
                    || (v.BiddingOptionID != null && v.BiddingOption!.Voting!.Episode!.Novel!.SeriesId == seriesId && !v.BiddingOption.Voting.Episode.Novel.IsDeleted)))
            .GroupBy(v => v.OwnerID!)
            .Select(g => new { ProfileId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProfileId, x => x.Count, cancellationToken);

        var comments = await context.Comments
            .Where(c => !c.Block
                && ((c.NovelID != null && c.Novel!.SeriesId == seriesId && !c.Novel.IsDeleted)
                    || (c.EpisodeID != null && c.Episode!.Novel!.SeriesId == seriesId && !c.Episode.IsDeleted && !c.Episode.Novel.IsDeleted)
                    || (c.ArticleID != null && c.Article!.SeriesId == seriesId && !c.Article.IsDeleted)))
            .GroupBy(c => c.ProfileID)
            .Select(g => new { ProfileId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ProfileId, x => x.Count, cancellationToken);

        // 追蹤時間是伺服器本地時間
        var firstFollows = await context.Follows
            .Where(f => f.NovelID != null && f.Novel!.SeriesId == seriesId && !f.Novel.IsDeleted)
            .GroupBy(f => f.FollowerID)
            .Select(g => new { ProfileId = g.Key, First = g.Min(f => f.UpdateTime) })
            .ToDictionaryAsync(x => x.ProfileId, x => x.First, cancellationToken);

        // money 欄位在 SQLite 測試不能直接加總，先取出再在記憶體加總；一個系列的 Involve 紀錄不多
        var involvingRows = await context.Involvings
            .Where(i => (i.NovelID != null && i.Novel!.SeriesId == seriesId && !i.Novel.IsDeleted)
                || (i.ArticleID != null && i.Article!.SeriesId == seriesId && !i.Article.IsDeleted))
            .Select(i => new { i.InvolverID, i.TotalValue })
            .ToListAsync(cancellationToken);
        var involvings = involvingRows
            .GroupBy(i => i.InvolverID)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.TotalValue));

        var ids = votes.Keys
            .Concat(comments.Keys)
            .Concat(firstFollows.Keys)
            .Concat(involvings.Keys)
            .Where(id => id != ownerId)
            .ToHashSet();
        if (ids.Count == 0)
        {
            return [];
        }

        var profiles = await context.Profiles
            .Where(p => ids.Contains(p.ProfileID) && !p.Banned)
            .Select(p => new { p.ProfileID, p.UserName })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        return profiles.ToDictionary(
            p => p.ProfileID,
            p => new CoreReaderMetrics(
                p.ProfileID,
                p.UserName,
                votes.GetValueOrDefault(p.ProfileID),
                comments.GetValueOrDefault(p.ProfileID),
                firstFollows.TryGetValue(p.ProfileID, out var first) ? Math.Max(0, (now - first).Days) : 0,
                involvings.GetValueOrDefault(p.ProfileID)));
    }
}
