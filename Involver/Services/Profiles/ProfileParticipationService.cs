using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Involver.Models.ViewModels.Profiles;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Profiles;

/// <summary>
/// 讀者的「我的參與」（Issue #299）：投過的投票、自己的選項與結果。投了什麼選項可能算個人隱私，只給本人看
/// </summary>
public interface IProfileParticipationService
{
    /// <summary>
    /// 讀者投過的投票，依投票先後由新到舊分頁。被撤銷的票、已刪除或被封鎖的作品與章節不列出
    /// </summary>
    /// <param name="profileId">讀者</param>
    /// <param name="pageIndex">頁碼，從 1 開始</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這一頁的投票紀錄</returns>
    Task<List<ParticipationRowViewModel>> GetVotesAsync(string profileId, int pageIndex, CancellationToken cancellationToken = default);

    /// <summary>
    /// 頁面頂部的身分說明：「你是《系列》的核心讀者」（Issue #340）
    /// </summary>
    /// <param name="profileId">讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>身分說明</returns>
    Task<List<ParticipationIdentityViewModel>> GetIdentitiesAsync(string profileId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="coreReaderService">核心讀者</param>
public class ProfileParticipationService(ApplicationDbContext context, ICoreReaderService coreReaderService) : IProfileParticipationService
{
    /// <summary>
    /// 一頁的筆數
    /// </summary>
    public const int PageSize = 20;

    /// <summary>
    /// 自己的選項在投票裡的結果。已結束時依 <see cref="VotingOutcome.GetLeaders"/>（和投票結束通知同一套判斷）；
    /// 進行中時和章節頁投票區塊一樣，平等模式比票數、自由模式比 In 幣，和最多的其他選項比較
    /// </summary>
    /// <param name="policy">投票模式</param>
    /// <param name="ended">投票是否已結束</param>
    /// <param name="myOptionId">自己選的選項</param>
    /// <param name="options">各選項的得票（不含撤銷的票）</param>
    /// <returns>結果、進行中的情勢（已結束時為 null）與還差多少</returns>
    public static (ParticipationOutcome Outcome, ParticipationStanding? Standing, decimal Gap) ResolveOutcome(
        PolicyType policy,
        bool ended,
        int myOptionId,
        IReadOnlyCollection<OptionTally> options)
    {
        if (ended)
        {
            var leaders = VotingOutcome.GetLeaders(policy, options);
            if (leaders.All(o => o.OptionId != myOptionId))
            {
                return (ParticipationOutcome.OtherPossibility, null, 0);
            }

            return (leaders.Count == 1 ? ParticipationOutcome.Chosen : ParticipationOutcome.Tied, null, 0);
        }

        decimal ValueOf(OptionTally o) => policy == PolicyType.Liberty ? o.Coins : o.Votes;
        var mine = options.FirstOrDefault(o => o.OptionId == myOptionId);
        var myValue = mine == null ? 0 : ValueOf(mine);
        var best = options.Where(o => o.OptionId != myOptionId).Select(ValueOf).DefaultIfEmpty(0).Max();
        var diff = myValue - best;

        return diff switch
        {
            > 0 => (ParticipationOutcome.InProgress, ParticipationStanding.Most, 0),
            0 => (ParticipationOutcome.InProgress, ParticipationStanding.Even, 0),
            _ => (ParticipationOutcome.InProgress, ParticipationStanding.Behind, -diff),
        };
    }

    /// <inheritdoc />
    public async Task<List<ParticipationIdentityViewModel>> GetIdentitiesAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        var series = await coreReaderService.GetSeriesOfReaderAsync(profileId, cancellationToken);
        return series
            .Select(s => new ParticipationIdentityViewModel($"你是《{s.SeriesTitle}》的核心讀者", "fa-star", $"/Series/{s.SeriesId}"))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<List<ParticipationRowViewModel>> GetVotesAsync(string profileId, int pageIndex, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);
        pageIndex = Math.Max(pageIndex, 1);
        var nowUtc = DateTime.UtcNow;

        // 每人每場投票只能投一張票，所以一張票就是一列
        var votes = await context.Votes
            .Where(v => v.OwnerID == profileId
                && v.RevokedAt == null
                && v.NormalOptionID != null
                && !v.NormalOption!.Voting!.Episode!.IsDeleted
                && (v.NormalOption.Voting.Episode.PublishAt == null || v.NormalOption.Voting.Episode.PublishAt <= nowUtc)
                && !v.NormalOption.Voting.Episode.Novel!.IsDeleted
                && !v.NormalOption.Voting.Episode.Novel.Block)
            .OrderByDescending(v => v.VoteID)
            .Skip((pageIndex - 1) * PageSize)
            .Take(PageSize)
            .Select(v => new
            {
                v.Value,
                v.CreatedAt,
                OptionId = v.NormalOptionID!.Value,
                OptionContent = v.NormalOption!.Content,
                v.NormalOption.VotingID,
                VotingTitle = v.NormalOption.Voting!.Title,
                v.NormalOption.Voting.Policy,
                v.NormalOption.Voting.End,
                v.NormalOption.Voting.EpisodeID,
                EpisodeTitle = v.NormalOption.Voting.Episode!.Title,
                v.NormalOption.Voting.Episode.NovelID,
                NovelTitle = v.NormalOption.Voting.Episode.Novel!.Title,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (votes.Count == 0)
        {
            return [];
        }

        var votingIds = votes.Select(v => v.VotingID).Distinct().ToList();
        var novelIds = votes.Select(v => v.NovelID).Distinct().ToList();

        // 被撤銷的票不算票數
        var tallies = (await context.NormalOptions
                .Where(o => votingIds.Contains(o.VotingID))
                .Select(o => new
                {
                    o.VotingID,
                    Tally = new OptionTally(o.NormalOptionID, o.Content, o.Votes!.Count(x => x.RevokedAt == null), o.TotalCoins),
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.VotingID, o => o.Tally);

        // 第幾集：和投票結束通知一樣，依已發布、未刪除的章節順序編號
        var episodeNumbers = (await context.Episodes
                .WherePublished(nowUtc)
                .Where(e => novelIds.Contains(e.NovelID) && !e.IsDeleted)
                .Select(e => new { e.NovelID, e.EpisodeID })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.NovelID)
            .SelectMany(g => g.OrderBy(e => e.EpisodeID).Select((e, index) => new { e.EpisodeID, Number = index + 1 }))
            .ToDictionary(e => e.EpisodeID, e => e.Number);

        // 作者標記「依這場投票寫成」的下一集（#350）；有好幾集時取最早的
        var nextEpisodes = (await context.Episodes
                .WherePublished(nowUtc)
                .Where(e => e.BasedOnVotingID != null && votingIds.Contains(e.BasedOnVotingID.Value) && !e.IsDeleted)
                .Select(e => new { VotingId = e.BasedOnVotingID!.Value, e.EpisodeID })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.VotingId)
            .ToDictionary(g => g.Key, g => g.Min(e => e.EpisodeID));

        return votes
            .Select(v =>
            {
                var (outcome, standing, gap) = ResolveOutcome(v.Policy, v.End, v.OptionId, tallies[v.VotingID].ToList());
                return new ParticipationRowViewModel
                {
                    VotingId = v.VotingID,
                    VotingTitle = v.VotingTitle,
                    Policy = v.Policy,
                    NovelId = v.NovelID,
                    NovelTitle = v.NovelTitle,
                    EpisodeId = v.EpisodeID,
                    EpisodeNumber = episodeNumbers.GetValueOrDefault(v.EpisodeID),
                    EpisodeTitle = v.EpisodeTitle,
                    OptionContent = v.OptionContent,
                    Coins = v.Value,
                    VotedAt = v.CreatedAt,
                    Outcome = outcome,
                    Standing = standing,
                    Gap = gap,
                    Trail = BuildTrail(outcome, nextEpisodes.TryGetValue(v.VotingID, out var next) ? next : null, episodeNumbers),
                };
            })
            .ToList();
    }

    /// <summary>
    /// 結果後面接著的連結：被選中時「寫進了第 N 集」；沒被選中或一樣多票時，作者標記了下一集就連到「故事接在第 N 集」
    /// </summary>
    /// <param name="outcome">結果</param>
    /// <param name="nextEpisodeId">作者標記的下一集；沒有時為 null</param>
    /// <param name="episodeNumbers">章節 ID 對應第幾集</param>
    /// <returns>連結</returns>
    private static List<ParticipationTrailStep> BuildTrail(
        ParticipationOutcome outcome,
        int? nextEpisodeId,
        IReadOnlyDictionary<int, int> episodeNumbers)
    {
        if (outcome == ParticipationOutcome.InProgress
            || nextEpisodeId is not { } episodeId
            || !episodeNumbers.TryGetValue(episodeId, out var number))
        {
            return [];
        }

        var url = $"/Episodes/Details?id={episodeId}";
        return outcome == ParticipationOutcome.Chosen
            ? [new ParticipationTrailStep($"寫進了第 {number} 集", url, "fa-feather-pointed")]
            : [new ParticipationTrailStep($"故事接在第 {number} 集", url, "fa-book-open")];
    }
}
