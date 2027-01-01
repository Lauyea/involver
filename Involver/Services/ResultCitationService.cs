using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 影響回流（Issue #340）：主線章節引用正典支線的結果（一場已結束的投票，或整條支線），
/// 通知當初選了被選中選項的讀者與 Involve 過支線的讀者，並讓「我的參與」接上「主線第 M 章引用了這個結果」
/// </summary>
public interface IResultCitationService
{
    /// <summary>
    /// 作者標記引用的頁面。章節要是作者自己的、已發布的主線章節，而且在沒有刪除的系列裡；
    /// 小說之後不再是主線時，還有引用的章節仍然可以打開，讓作者取消
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="episodeId">主線章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面資料；不符合條件時為 null</returns>
    Task<CitationEditor> GetEditorAsync(string ownerId, int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 標記主線章節引用一個結果，並通知相關的讀者
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="episodeId">主線章節 ID</param>
    /// <param name="value">表單值：投票為 v:ID，整條支線為 n:ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果與通知人數</returns>
    Task<CitationResult> AddAsync(string ownerId, int episodeId, string value, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取消一筆引用（已送出的通知不會收回）
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="citationId">引用紀錄 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<CitationResult> RemoveAsync(string ownerId, int citationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 主線章節末尾的「這一章引用的支線結果」
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>引用；被引用的支線已刪除或被封鎖時不列出</returns>
    Task<List<EpisodeCitationLink>> GetEpisodeCitationsAsync(int episodeId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="notificationSetter">通知</param>
public class ResultCitationService(ApplicationDbContext context, INotificationSetter notificationSetter) : IResultCitationService
{
    private const string VotingPrefix = "v:";
    private const string NovelPrefix = "n:";

    /// <inheritdoc />
    public async Task<CitationEditor> GetEditorAsync(string ownerId, int episodeId, CancellationToken cancellationToken = default)
    {
        var episode = await FindOwnedEpisodeAsync(ownerId, episodeId, cancellationToken);
        if (episode == null)
        {
            return null;
        }

        var sideStories = episode.CanCite ? await GetSideStoriesAsync(episode.SeriesId!.Value, cancellationToken) : [];
        var optionsByValue = sideStories
            .SelectMany(s => s.Options.Select(o => (Story: s, Option: o)))
            .ToDictionary(x => x.Option.Value);

        var cited = await context.EpisodeCitations
            .Where(c => c.EpisodeId == episodeId)
            .OrderBy(c => c.EpisodeCitationId)
            .Select(c => new
            {
                c.EpisodeCitationId,
                c.VotingId,
                c.NovelId,
                VotingTitle = c.VotingId != null ? c.Voting!.Title : null,
                SideStoryTitle = c.VotingId != null ? c.Voting!.Episode!.Novel!.Title : c.Novel!.Title,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (!episode.CanCite && cited.Count == 0)
        {
            return null;
        }

        // 標記之後不再符合條件的引用也要列出來，否則作者看不到、也取消不了，章節末尾卻可能還在顯示
        var citations = cited
            .Select(c => optionsByValue.TryGetValue(ValueOf(c.VotingId, c.NovelId), out var x)
                ? new CitationView(c.EpisodeCitationId, x.Story.Title, x.Option)
                : new CitationView(
                    c.EpisodeCitationId,
                    c.SideStoryTitle,
                    new CitationOption(ValueOf(c.VotingId, c.NovelId), c.VotingId == null ? $"整條支線《{c.SideStoryTitle}》" : $"〈{c.VotingTitle}〉的結果", null),
                    IsOutdated: true))
            .ToList();

        // 已經引用的結果不再列在選單裡
        var citedValues = citations.Select(c => c.Option.Value).ToHashSet();
        var available = sideStories
            .Select(s => s with { Options = s.Options.Where(o => !citedValues.Contains(o.Value)).ToList() })
            .Where(s => s.Options.Count > 0)
            .ToList();

        return new CitationEditor(
            episode.EpisodeId,
            episode.Title,
            episode.NovelId,
            episode.NovelTitle,
            episode.SeriesId,
            episode.SeriesTitle,
            episode.CanCite,
            citations,
            available);
    }

    /// <inheritdoc />
    public async Task<CitationResult> AddAsync(string ownerId, int episodeId, string value, CancellationToken cancellationToken = default)
    {
        var episode = await FindOwnedEpisodeAsync(ownerId, episodeId, cancellationToken);
        if (episode is not { CanCite: true })
        {
            return new CitationResult("只有已發布的主線章節可以引用支線的結果。");
        }

        var sideStories = await GetSideStoriesAsync(episode.SeriesId!.Value, cancellationToken);
        var target = sideStories
            .SelectMany(s => s.Options.Select(o => (Story: s, Option: o)))
            .FirstOrDefault(x => x.Option.Value == value);
        if (target.Story == null)
        {
            return new CitationResult("請選擇這個系列裡正典支線已結束的投票，或整條支線。");
        }

        int? votingId = value.StartsWith(VotingPrefix, StringComparison.Ordinal) ? int.Parse(value[VotingPrefix.Length..]) : null;
        int? novelId = votingId == null ? target.Story.NovelId : null;
        var exists = await context.EpisodeCitations
            .AnyAsync(c => c.EpisodeId == episodeId && c.VotingId == votingId && c.NovelId == novelId, cancellationToken);
        if (exists)
        {
            return new CitationResult("這一章已經引用過這個結果。");
        }

        context.EpisodeCitations.Add(new EpisodeCitation
        {
            EpisodeId = episodeId,
            VotingId = votingId,
            NovelId = novelId,
            CreatedAt = DateTime.UtcNow,
        });
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 重複送出時唯一索引擋下第二筆，不重複通知
            context.ChangeTracker.Clear();
            return new CitationResult("這一章已經引用過這個結果。");
        }

        var notices = await GetNoticesAsync(target.Story, votingId, cancellationToken);
        var notified = await notificationSetter.ForResultCitedAsync(notices, ownerId, episodeId, episode.Title, cancellationToken);
        return new CitationResult(null, notified);
    }

    /// <inheritdoc />
    public async Task<CitationResult> RemoveAsync(string ownerId, int citationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return new CitationResult("找不到這筆引用。");
        }

        var removed = await context.EpisodeCitations
            .Where(c => c.EpisodeCitationId == citationId && c.Episode!.Novel!.ProfileID == ownerId)
            .ExecuteDeleteAsync(cancellationToken);
        return removed == 0 ? new CitationResult("找不到這筆引用。") : new CitationResult(null);
    }

    /// <inheritdoc />
    public async Task<List<EpisodeCitationLink>> GetEpisodeCitationsAsync(int episodeId, CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var rows = await context.EpisodeCitations
            .Where(c => c.EpisodeId == episodeId)
            .OrderBy(c => c.EpisodeCitationId)
            .Select(c => new
            {
                c.VotingId,
                SideStoryId = c.VotingId != null ? c.Voting!.Episode!.NovelID : c.NovelId!.Value,
                SideStoryTitle = c.VotingId != null ? c.Voting!.Episode!.Novel!.Title : c.Novel!.Title,
                SideStoryDeleted = c.VotingId != null
                    ? c.Voting!.Episode!.IsDeleted || c.Voting.Episode.Novel!.IsDeleted || c.Voting.Episode.Novel.Block
                        || c.Voting.Episode.Novel.Visibility != NovelVisibility.Public
                    : c.Novel!.IsDeleted || c.Novel.Block || c.Novel.Visibility != NovelVisibility.Public,
                // 投票所在的評論被封鎖時，連過去看不到那場投票（Issue #426）
                VotingBlocked = c.VotingId != null && c.Voting!.CommentID != null && c.Voting.Comment!.Block,
                VotingTitle = c.VotingId != null ? c.Voting!.Title : null,
                VotingEpisodeId = c.VotingId != null ? c.Voting!.EpisodeID : (int?)null,
                VotingEpisodePublishAt = c.VotingId != null ? c.Voting!.Episode!.PublishAt : null,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => !r.SideStoryDeleted && !r.VotingBlocked && (r.VotingEpisodePublishAt == null || r.VotingEpisodePublishAt <= nowUtc))
            .Select(r => r.VotingId == null
                ? new EpisodeCitationLink(r.SideStoryId, r.SideStoryTitle, null, $"/Novels/Details/{r.SideStoryId}")
                : new EpisodeCitationLink(r.SideStoryId, r.SideStoryTitle, $"〈{r.VotingTitle}〉的結果", $"/Episodes/Details?id={r.VotingEpisodeId}#voting-{r.VotingId}"))
            .ToList();
    }

    /// <summary>
    /// 表單值
    /// </summary>
    /// <param name="votingId">投票 ID</param>
    /// <param name="novelId">支線小說 ID</param>
    /// <returns>投票為 v:ID，整條支線為 n:ID</returns>
    private static string ValueOf(int? votingId, int? novelId)
        => votingId is { } v ? $"{VotingPrefix}{v}" : $"{NovelPrefix}{novelId}";

    /// <summary>
    /// 作者自己的、已發布的章節，以及它現在能不能引用（是主線，而且在沒有刪除的系列裡）。引用會通知投票者，所以小說不公開時也不行
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>章節資料；不符合時為 null</returns>
    private async Task<OwnedEpisode> FindOwnedEpisodeAsync(string ownerId, int episodeId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return null;
        }

        return await context.Episodes
            .WhereReadable(ContentViewer.Anonymous, DateTime.UtcNow)
            .Where(e => e.EpisodeID == episodeId && e.Novel!.ProfileID == ownerId)
            .Select(e => new
            {
                e.EpisodeID,
                e.Title,
                e.NovelID,
                NovelTitle = e.Novel!.Title,
                IsInSeries = e.Novel.SeriesId != null && !e.Novel.Series!.IsDeleted,
                IsMainLine = e.Novel.SeriesRole == NovelSeriesRole.MainLine,
                e.Novel.SeriesId,
                SeriesTitle = e.Novel.Series!.Title,
            })
            .Select(e => new OwnedEpisode(
                e.EpisodeID,
                e.Title,
                e.NovelID,
                e.NovelTitle,
                e.IsInSeries ? e.SeriesId : null,
                e.IsInSeries ? e.SeriesTitle : null,
                e.IsInSeries && e.IsMainLine))
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// 系列裡的正典支線，以及每條支線已發布章節裡已結束、有結果的投票
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>支線與可以引用的結果</returns>
    private async Task<List<CitationSideStory>> GetSideStoriesAsync(int seriesId, CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var novels = await context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .Where(n => n.SeriesId == seriesId && n.SeriesRole == NovelSeriesRole.CanonSideStory)
            .OrderBy(n => n.NovelID)
            .Select(n => new { n.NovelID, n.Title })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (novels.Count == 0)
        {
            return [];
        }

        var novelIds = novels.Select(n => n.NovelID).ToList();
        var episodeNumbers = await GetEpisodeNumbersAsync(novelIds, nowUtc, cancellationToken);
        var votings = await context.Votings
            .Where(v => v.End && novelIds.Contains(v.Episode!.NovelID) && !v.Episode.IsDeleted)
            .Where(v => v.Episode!.PublishAt == null || v.Episode.PublishAt <= nowUtc)
            .WhereCommentNotBlocked()
            .OrderBy(v => v.EpisodeID)
            .ThenBy(v => v.VotingID)
            .Select(v => new { v.VotingID, v.Title, v.EpisodeID, v.Episode!.NovelID })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var leaders = await GetLeadersAsync(votings.Select(v => v.VotingID).ToList(), cancellationToken);

        return novels
            .Select(n => new CitationSideStory(
                n.NovelID,
                n.Title,
                [
                    new CitationOption($"{NovelPrefix}{n.NovelID}", $"整條支線《{n.Title}》", $"/Novels/Details/{n.NovelID}"),
                    .. votings
                        .Where(v => v.NovelID == n.NovelID && leaders.GetValueOrDefault(v.VotingID)?.Count > 0)
                        .Select(v => new CitationOption(
                            $"{VotingPrefix}{v.VotingID}",
                            $"第 {episodeNumbers.GetValueOrDefault(v.EpisodeID)} 集〈{v.Title}〉：被選中的是{string.Join("、", leaders[v.VotingID].Select(o => $"「{o.Content}」"))}",
                            $"/Episodes/Details?id={v.EpisodeID}#voting-{v.VotingID}")),
                ]))
            .ToList();
    }

    /// <summary>
    /// 要通知的讀者：選了被選中選項的讀者（每人取第一場），引用整條支線時再加上 Involve 過支線的讀者
    /// </summary>
    /// <param name="story">被引用的支線</param>
    /// <param name="votingId">被引用的投票；引用整條支線時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>每位讀者一則</returns>
    private async Task<List<CitationNotice>> GetNoticesAsync(CitationSideStory story, int? votingId, CancellationToken cancellationToken)
    {
        var votingIds = story.Options
            .Where(o => o.Value.StartsWith(VotingPrefix, StringComparison.Ordinal))
            .Select(o => int.Parse(o.Value[VotingPrefix.Length..]))
            .Where(id => votingId == null || id == votingId)
            .ToList();
        var leaders = await GetLeadersAsync(votingIds, cancellationToken);
        var leaderIds = leaders.Values.SelectMany(l => l.Select(o => o.OptionId)).ToList();

        var voters = await context.Votes
            .Where(v => v.RevokedAt == null && v.NormalOptionID != null && leaderIds.Contains(v.NormalOptionID.Value) && v.OwnerID != null)
            .OrderBy(v => v.NormalOption!.VotingID)
            .ThenBy(v => v.VoteID)
            .Select(v => new { v.OwnerID, VotingTitle = v.NormalOption!.Voting!.Title, v.NormalOption.Content })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var notices = voters
            .GroupBy(v => v.OwnerID)
            .Select(g => new CitationNotice(g.Key, story.Title, g.First().VotingTitle, g.First().Content))
            .ToList();

        if (votingId == null)
        {
            var notified = notices.Select(n => n.ReaderId).ToHashSet();
            var funders = await context.Involvings
                .Where(i => i.NovelID == story.NovelId)
                .Select(i => i.InvolverID)
                .Distinct()
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            notices.AddRange(funders
                .Where(id => !notified.Contains(id))
                .Order(StringComparer.Ordinal)
                .Select(id => new CitationNotice(id, story.Title, null, null)));
        }

        return notices;
    }

    /// <summary>
    /// 已結束投票被選中的選項（和投票結束通知、「我的參與」同一套判斷，不含撤銷的票）
    /// </summary>
    /// <param name="votingIds">投票 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投票 ID 對應被選中的選項；沒有任何票時是空的清單</returns>
    private async Task<Dictionary<int, IReadOnlyList<OptionTally>>> GetLeadersAsync(List<int> votingIds, CancellationToken cancellationToken)
    {
        if (votingIds.Count == 0)
        {
            return [];
        }

        var policies = await context.Votings
            .Where(v => votingIds.Contains(v.VotingID))
            .Select(v => new { v.VotingID, v.Policy })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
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

        return policies.ToDictionary(p => p.VotingID, p => VotingOutcome.GetLeaders(p.Policy, tallies[p.VotingID]));
    }

    /// <summary>
    /// 第幾集：依已發布、未刪除的章節順序編號（和「我的參與」相同）
    /// </summary>
    /// <param name="novelIds">小說 ID</param>
    /// <param name="nowUtc">現在時間（UTC）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>章節 ID 對應第幾集</returns>
    private async Task<Dictionary<int, int>> GetEpisodeNumbersAsync(List<int> novelIds, DateTime nowUtc, CancellationToken cancellationToken)
    {
        return (await context.Episodes
                .WherePublished(nowUtc)
                .Where(e => novelIds.Contains(e.NovelID) && !e.IsDeleted)
                .Select(e => new { e.NovelID, e.EpisodeID })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .GroupBy(e => e.NovelID)
            .SelectMany(g => g.OrderBy(e => e.EpisodeID).Select((e, index) => new { e.EpisodeID, Number = index + 1 }))
            .ToDictionary(e => e.EpisodeID, e => e.Number);
    }

    /// <summary>
    /// 作者自己的章節
    /// </summary>
    /// <param name="EpisodeId">章節 ID</param>
    /// <param name="Title">章節標題</param>
    /// <param name="NovelId">小說 ID</param>
    /// <param name="NovelTitle">小說標題</param>
    /// <param name="SeriesId">系列 ID；不在系列裡時為 null</param>
    /// <param name="SeriesTitle">系列標題；不在系列裡時為 null</param>
    /// <param name="CanCite">是系列的主線，可以引用支線的結果</param>
    private sealed record OwnedEpisode(int EpisodeId, string Title, int NovelId, string NovelTitle, int? SeriesId, string SeriesTitle, bool CanCite);
}
