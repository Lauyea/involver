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
    /// 取得放在這些評論裡的投票，看得到結果的附上簡易結果（Issue #487）
    /// </summary>
    /// <param name="commentIds">評論 ID</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>以評論 ID 為鍵的投票摘要；沒有投票的評論不在裡面</returns>
    Task<Dictionary<int, VotingSummaryDto>> GetByCommentsAsync(IReadOnlyCollection<int> commentIds, string? currentUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得一章的所有投票，章節投票與評論投票都包含，依建立順序排列，不含簡易結果。章節能不能看由呼叫端先檢查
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
    /// <summary>
    /// 簡易結果最多列出幾個選項；超過時只列最高的 <see cref="TopOptionsCount"/> 個，最後一行留給「還有 N 個選項」
    /// </summary>
    private const int MaxListedOptions = 4;

    /// <summary>
    /// 選項太多時列出最高的幾個
    /// </summary>
    private const int TopOptionsCount = 3;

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
        await AddResultsAsync(votings, currentUserId, cancellationToken);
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

    /// <summary>
    /// 替看得到結果的投票（投過了，或已經截止）加上簡易結果。全部投票的選項一次查完
    /// </summary>
    /// <param name="votings">投票摘要</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task AddResultsAsync(List<VotingSummaryDto> votings, string? currentUserId, CancellationToken cancellationToken)
    {
        var visible = votings.Where(v => !v.IsOpen || v.HasVoted == true).ToList();
        if (visible.Count == 0)
        {
            return;
        }

        var votingIds = visible.Select(v => v.VotingId).ToList();
        var options = (await context.NormalOptions
                .Where(o => votingIds.Contains(o.VotingID))
                .OrderBy(o => o.NormalOptionID)
                .Select(o => new
                {
                    o.VotingID,
                    o.Voting!.Policy,
                    Tally = new OptionTally(o.NormalOptionID, o.Content, o.Votes!.Count(x => x.RevokedAt == null), o.TotalCoins),
                    IsMine = currentUserId != null && o.Votes!.Any(x => x.OwnerID == currentUserId)
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.VotingID);

        foreach (var voting in visible)
        {
            var all = options[voting.VotingId].ToList();
            if (all.Count == 0)
            {
                continue;
            }

            var policy = all[0].Policy;
            var tallies = all.Select(o => o.Tally).ToList();
            var winnerIds = voting.IsOpen ? [] : VotingOutcome.GetLeaders(policy, tallies).Select(o => o.OptionId).ToHashSet();
            var mineIds = all.Where(o => o.IsMine).Select(o => o.Tally.OptionId).ToHashSet();
            var listed = tallies.Count <= MaxListedOptions
                ? tallies
                : VotingOutcome.Rank(policy, tallies).Take(TopOptionsCount).ToList();

            voting.Results = new VotingResultsDto
            {
                Policy = policy,
                TotalNumber = tallies.Sum(o => o.Votes),
                TotalCoins = tallies.Sum(o => o.Coins),
                HiddenOptionsCount = tallies.Count - listed.Count,
                Options = [.. listed.Select(o => new VotingResultOptionDto
                {
                    OptionId = o.OptionId,
                    Content = o.Content,
                    VotesCount = o.Votes,
                    TotalCoins = o.Coins,
                    IsMine = mineIds.Contains(o.OptionId),
                    IsWinner = winnerIds.Contains(o.OptionId)
                })]
            };
        }
    }
}
