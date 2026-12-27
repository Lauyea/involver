#nullable enable

using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Helpers;
using Involver.Models.ViewModels.Api;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 投票的摘要（Issue #426），給評論區與章節頁的安價與投票列表使用。所在評論被封鎖的投票都不回傳
/// </summary>
public interface IVotingSummaryService
{
    /// <summary>
    /// 取得放在這些評論裡的投票
    /// </summary>
    /// <param name="commentIds">評論 ID</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>以評論 ID 為鍵的投票摘要；沒有投票的評論不在裡面</returns>
    Task<Dictionary<int, VotingSummaryDto>> GetByCommentsAsync(IReadOnlyCollection<int> commentIds, string? currentUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得一章的所有投票，章節投票與評論投票都包含，依建立順序排列。章節能不能看由呼叫端先檢查
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投票摘要</returns>
    Task<List<VotingSummaryDto>> GetByEpisodeAsync(int episodeId, string? currentUserId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="timeProvider">目前時間</param>
public class VotingSummaryService(ApplicationDbContext context, TimeProvider timeProvider) : IVotingSummaryService
{
    /// <inheritdoc />
    public async Task<Dictionary<int, VotingSummaryDto>> GetByCommentsAsync(IReadOnlyCollection<int> commentIds, string? currentUserId, CancellationToken cancellationToken = default)
    {
        if (commentIds.Count == 0)
        {
            return [];
        }

        var votings = await GetAsync(
            context.Votings.Where(v => v.CommentID != null && commentIds.Contains(v.CommentID.Value)),
            currentUserId,
            cancellationToken);
        return votings.ToDictionary(v => v.CommentId!.Value);
    }

    /// <inheritdoc />
    public Task<List<VotingSummaryDto>> GetByEpisodeAsync(int episodeId, string? currentUserId, CancellationToken cancellationToken = default)
        => GetAsync(context.Votings.Where(v => v.EpisodeID == episodeId), currentUserId, cancellationToken);

    /// <summary>
    /// 把投票查詢轉成摘要
    /// </summary>
    /// <param name="query">要取得的投票</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>依投票 ID 排列的摘要</returns>
    private async Task<List<VotingSummaryDto>> GetAsync(IQueryable<Voting> query, string? currentUserId, CancellationToken cancellationToken)
    {
        var rows = await query
            .WhereCommentNotBlocked()
            .OrderBy(v => v.VotingID)
            .Select(v => new
            {
                v.VotingID,
                v.CommentID,
                v.Title,
                v.End,
                v.Limit,
                v.DeadLine,
                v.NumberLimit,
                v.CoinLimit,
                // 被撤銷的票不算票數，但投過的人不能再投
                VotesCount = context.Votes.Count(x => x.NormalOption!.VotingID == v.VotingID && x.RevokedAt == null),
                HasVoted = currentUserId != null && context.Votes.Any(x => x.NormalOption!.VotingID == v.VotingID && x.OwnerID == currentUserId)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 投票期限是伺服器時間
        var now = timeProvider.GetLocalNow().DateTime;
        return [.. rows.Select(v => new VotingSummaryDto
        {
            VotingId = v.VotingID,
            CommentId = v.CommentID,
            Title = v.Title,
            IsOpen = !CountdownHelper.IsVotingEnded(v.End, v.Limit, v.DeadLine, now),
            ClosingText = CountdownHelper.GetVotingClosingText(v.Limit, v.DeadLine, v.NumberLimit, v.CoinLimit),
            RemainingMilliseconds = CountdownHelper.GetVotingRemainingMilliseconds(v.End, v.Limit, v.DeadLine, now),
            VotesCount = v.VotesCount,
            HasVoted = currentUserId == null ? null : v.HasVoted
        })];
    }
}
