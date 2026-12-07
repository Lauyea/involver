using DataAccess.Data;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.Abuse;

using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Admin;

/// <summary>
/// 一位用戶的投票狀況（後台用戶詳細資料頁）
/// </summary>
/// <param name="ActiveVotes">有效的票（不含實體 In 幣的票）</param>
/// <param name="ActiveCoins">有效的票投入的 In 幣（不含實體 In 幣）</param>
/// <param name="RealCoinVotes">用實體 In 幣投的有效票：牽涉作者分潤，不會自動撤銷</param>
/// <param name="RevokedVotes">已撤銷的票</param>
public sealed record VoteRevocationSummary(int ActiveVotes, decimal ActiveCoins, int RealCoinVotes, int RevokedVotes);

/// <summary>
/// 撤銷或恢復的結果
/// </summary>
/// <param name="Votes">撤銷或恢復的票數</param>
/// <param name="Coins">撤銷或恢復的 In 幣</param>
/// <param name="EndedVotings">其中已結束的投票數（已通知主辦者）</param>
public sealed record VoteRevocationResult(int Votes, decimal Coins, int EndedVotings);

/// <summary>
/// 撤銷用戶的投票影響（Issue #327）：封鎖帳號時把它的票從選項、投票、作品的 In 幣與讀者參與（<c>Involvings</c>）扣回，解除封鎖時恢復。
/// 票只標記 <see cref="DataAccess.Models.NovelModel.Vote.RevokedAt"/>，不刪除，花掉的 In 幣也不退還。
/// 實體 In 幣的票牽涉作者分潤，不自動撤銷
/// </summary>
public interface IVoteRevocationService
{
    /// <summary>
    /// 取得用戶的投票狀況
    /// </summary>
    /// <param name="profileId">用戶 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投票狀況</returns>
    Task<VoteRevocationSummary> GetSummaryAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤銷用戶所有有效的虛擬 In 幣票與免費票。呼叫端沒有開交易時，服務會自己開一個
    /// </summary>
    /// <param name="profileId">用戶 ID</param>
    /// <param name="utcNow">目前的 UTC 時間</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<VoteRevocationResult> RevokeAsync(string profileId, DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>
    /// 恢復用戶被撤銷的票。呼叫端沒有開交易時，服務會自己開一個
    /// </summary>
    /// <param name="profileId">用戶 ID</param>
    /// <param name="utcNow">目前的 UTC 時間</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<VoteRevocationResult> RestoreAsync(string profileId, DateTime utcNow, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class VoteRevocationService(ApplicationDbContext context, INotificationSetter notificationSetter) : IVoteRevocationService
{
    /// <summary>
    /// 一張要撤銷或恢復的票
    /// </summary>
    private sealed record VoteRow(
        int VoteId,
        decimal Value,
        DateTime? CreatedAt,
        int OptionId,
        int VotingId,
        string VotingTitle,
        string VotingOwnerId,
        bool VotingEnded,
        int NovelId);

    /// <inheritdoc />
    public async Task<VoteRevocationSummary> GetSummaryAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var votes = await context.Votes
            .Where(v => v.OwnerID == profileId && v.NormalOptionID != null)
            .GroupBy(v => new { Revoked = v.RevokedAt != null, Real = v.CoinType == CoinType.Real })
            .Select(g => new { g.Key.Revoked, g.Key.Real, Count = g.Count(), Coins = g.Sum(v => v.Value) })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new VoteRevocationSummary(
            votes.Where(v => !v.Revoked && !v.Real).Sum(v => v.Count),
            votes.Where(v => !v.Revoked && !v.Real).Sum(v => v.Coins),
            votes.Where(v => !v.Revoked && v.Real).Sum(v => v.Count),
            votes.Where(v => v.Revoked).Sum(v => v.Count));
    }

    /// <inheritdoc />
    public async Task<VoteRevocationResult> RevokeAsync(string profileId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var votes = await LoadAsync(profileId, revoked: false, cancellationToken);
        return await ApplyAsync(profileId, votes, sign: -1, revokedAt: utcNow, utcNow, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<VoteRevocationResult> RestoreAsync(string profileId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var votes = await LoadAsync(profileId, revoked: true, cancellationToken);
        return await ApplyAsync(profileId, votes, sign: 1, revokedAt: null, utcNow, cancellationToken);
    }

    /// <summary>
    /// 載入用戶的有效票（不含實體 In 幣）或已撤銷的票
    /// </summary>
    private Task<List<VoteRow>> LoadAsync(string profileId, bool revoked, CancellationToken cancellationToken)
    {
        return context.Votes
            .Where(v => v.OwnerID == profileId && v.NormalOptionID != null)
            .Where(v => revoked ? v.RevokedAt != null : v.RevokedAt == null && v.CoinType != CoinType.Real)
            .Select(v => new VoteRow(
                v.VoteID,
                v.Value,
                v.CreatedAt,
                v.NormalOptionID!.Value,
                v.NormalOption!.VotingID,
                v.NormalOption.Voting!.Title,
                v.NormalOption.Voting.Episode!.Novel!.ProfileID,
                v.NormalOption.Voting.End,
                v.NormalOption.Voting.Episode.NovelID))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 把票從統計數字扣回（sign = -1）或加回（sign = 1），並更新撤銷時間。
    /// 扣回時不讓數字變成負數；作品與讀者參與的月累積只扣回本月的票（上個月的已經在月初歸零）
    /// </summary>
    private async Task<VoteRevocationResult> ApplyAsync(
        string profileId,
        List<VoteRow> votes,
        int sign,
        DateTime? revokedAt,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (votes.Count == 0)
        {
            return new VoteRevocationResult(0, 0, 0);
        }

        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var monthStart = VoteTrust.MonthStartUtc(utcNow);

        foreach (var option in votes.GroupBy(v => v.OptionId))
        {
            var coins = sign * option.Sum(v => v.Value);
            await context.NormalOptions
                .Where(o => o.NormalOptionID == option.Key)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.TotalCoins, o => o.TotalCoins + coins < 0 ? 0 : o.TotalCoins + coins),
                    cancellationToken);
        }

        foreach (var voting in votes.GroupBy(v => v.VotingId))
        {
            // Voting.TotalCoins 是整數（票價都是整數 In 幣）
            var coins = sign * (int)voting.Sum(v => v.Value);
            var count = sign * voting.Count();
            await context.Votings
                .Where(v => v.VotingID == voting.Key)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(v => v.TotalCoins, v => v.TotalCoins + coins < 0 ? 0 : v.TotalCoins + coins)
                    .SetProperty(v => v.TotalNumber, v => v.TotalNumber + count < 0 ? 0 : v.TotalNumber + count),
                    cancellationToken);
        }

        foreach (var novel in votes.GroupBy(v => v.NovelId))
        {
            var total = sign * novel.Sum(v => v.Value);
            var monthly = sign * novel.Where(v => v.CreatedAt >= monthStart).Sum(v => v.Value);
            await context.Novels
                .Where(n => n.NovelID == novel.Key)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.TotalCoins, n => n.TotalCoins + total < 0 ? 0 : n.TotalCoins + total)
                    .SetProperty(n => n.MonthlyCoins, n => n.MonthlyCoins + monthly < 0 ? 0 : n.MonthlyCoins + monthly),
                    cancellationToken);

            // 讀者參與（作者看到的支持者排行）：投票時累加了票價，這裡一起扣回或加回
            await context.Involvings
                .Where(i => i.NovelID == novel.Key && i.InvolverID == profileId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.TotalValue, i => i.TotalValue + total < 0 ? 0 : i.TotalValue + total)
                    .SetProperty(i => i.MonthlyValue, i => i.MonthlyValue + monthly < 0 ? 0 : i.MonthlyValue + monthly),
                    cancellationToken);
        }

        var voteIds = votes.Select(v => v.VoteId).ToList();
        await context.Votes
            .Where(v => voteIds.Contains(v.VoteID))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.RevokedAt, revokedAt), cancellationToken);

        // 進行中的投票會直接看到新的數字；已結束的投票結果可能改變，通知主辦者
        var ended = votes
            .Where(v => v.VotingEnded)
            .GroupBy(v => new { v.VotingId, v.VotingTitle, v.VotingOwnerId })
            .ToList();
        foreach (var voting in ended)
        {
            await notificationSetter.ForVotesRevokedAsync(
                voting.Key.VotingOwnerId, voting.Key.VotingTitle, voting.Count(), restored: sign > 0, cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new VoteRevocationResult(votes.Count, votes.Sum(v => v.Value), ended.Count);
    }
}
