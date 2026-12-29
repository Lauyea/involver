using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.StatisticalData;
using DataAccess.Services;
using DataAccess.Services.Abuse;

using Involver.Models.ViewModels.Dashboard;
using Involver.Services.Admin;
using Involver.Services.Recommendations;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Creator;

/// <summary>
/// 一張票的來源資料（不含投票者）
/// </summary>
/// <param name="OptionId">選項 ID</param>
/// <param name="Value">票價</param>
/// <param name="CoinType">幣別；免費投票與舊票為 null</param>
/// <param name="CreatedAt">投票時間（UTC）；舊票為 null</param>
/// <param name="Revoked">是否被撤銷</param>
/// <param name="EnrolledAt">投票者的註冊時間（伺服器本地時間）</param>
public sealed record VoteSource(int OptionId, decimal Value, CoinType? CoinType, DateTime? CreatedAt, bool Revoked, DateTime EnrolledAt);

/// <summary>
/// 一次投票的票來源統計
/// </summary>
/// <param name="NewAccountShare">來自新帳號的比例；沒有有效票時為 null</param>
/// <param name="WinnerNewAccountShare">勝出選項來自新帳號的比例；沒有勝出選項時為 null</param>
/// <param name="VirtualShare">虛擬 In 幣占投入 In 幣的比例；沒有投入 In 幣時為 null</param>
/// <param name="RevokedVotes">被撤銷的票數</param>
/// <param name="UnknownVotes">無法判斷的舊票數</param>
public sealed record VoteSourceStats(double? NewAccountShare, double? WinnerNewAccountShare, double? VirtualShare, int RevokedVotes, int UnknownVotes);

/// <summary>
/// 創作者中心 B-3 讀者與互動：追蹤人數成長、每次投票的參與人數、投入 In 幣、勝出選項與票的來源
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="userManager">帳號管理</param>
/// <param name="recommendationSettings">推薦設定（新帳號的天數）</param>
public class ReadersModel(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    IRecommendationSettingsService recommendationSettings) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 統計一次投票的票來源（Issue #327）。有投入 In 幣時以 In 幣計算比例，免費投票以票數計算；
    /// 勝出選項依投票模式：平等模式看票數、自由模式看 In 幣。被撤銷的票不計入比例
    /// </summary>
    /// <param name="votes">這次投票的所有票</param>
    /// <param name="policy">投票模式</param>
    /// <param name="winnerOptionId">勝出選項；沒有時為 null</param>
    /// <param name="newAccountDays">新帳號天數</param>
    /// <param name="localUtcOffset">伺服器本地時間與 UTC 的時差</param>
    /// <returns>統計</returns>
    public static VoteSourceStats SummarizeSources(
        IEnumerable<VoteSource> votes,
        PolicyType policy,
        int? winnerOptionId,
        int newAccountDays,
        TimeSpan localUtcOffset)
    {
        var all = votes.ToList();
        var active = all.Where(v => !v.Revoked).ToList();
        bool IsNew(VoteSource v) => VoteTrust.WasNewAccountWhenVoting(v.CreatedAt, v.EnrolledAt, newAccountDays, localUtcOffset);

        // 依 In 幣或票數算比例；分母為 0 時為 null
        static double? Share(List<VoteSource> source, Func<VoteSource, bool> predicate, bool byCoins)
        {
            var total = byCoins ? source.Sum(v => v.Value) : source.Count;
            if (total == 0)
            {
                return null;
            }

            var part = byCoins ? source.Where(predicate).Sum(v => v.Value) : source.Count(predicate);
            return (double)(part / total);
        }

        var hasCoins = active.Sum(v => v.Value) > 0;
        var winnerVotes = winnerOptionId is { } id ? active.Where(v => v.OptionId == id).ToList() : [];
        var winnerByCoins = policy == PolicyType.Liberty && winnerVotes.Sum(v => v.Value) > 0;

        return new VoteSourceStats(
            Share(active, IsNew, hasCoins),
            winnerOptionId is null ? null : Share(winnerVotes, IsNew, winnerByCoins),
            hasCoins ? Share(active, v => v.CoinType == CoinType.Virtual, byCoins: true) : null,
            all.Count(v => v.Revoked),
            active.Count(v => v.CreatedAt == null));
    }

    /// <summary>
    /// 投票列表的筆數
    /// </summary>
    public const int VotingCount = 20;

    /// <summary>
    /// 一次投票的結果
    /// </summary>
    public class VotingRow
    {
        /// <summary>投票 ID</summary>
        public int VotingId { get; init; }

        /// <summary>投票標題</summary>
        public string Title { get; init; }

        /// <summary>作品標題</summary>
        public string NovelTitle { get; init; }

        /// <summary>章節 ID</summary>
        public int EpisodeId { get; init; }

        /// <summary>章節標題</summary>
        public string EpisodeTitle { get; init; }

        /// <summary>投票模式</summary>
        public PolicyType Policy { get; init; }

        /// <summary>是否已結束</summary>
        public bool End { get; init; }

        /// <summary>建立時間</summary>
        public DateTime CreateTime { get; init; }

        /// <summary>參與人數</summary>
        public int Participants { get; init; }

        /// <summary>投入 In 幣</summary>
        public decimal Coins { get; init; }

        /// <summary>勝出（目前領先）的選項</summary>
        public string Winner { get; init; }

        /// <summary>
        /// 來自新帳號（投票時註冊未滿天數）的比例（0～1）：有投入 In 幣時以 In 幣計算，免費投票以票數計算。沒有有效票時為 null
        /// </summary>
        public double? NewAccountShare { get; init; }

        /// <summary>勝出選項來自新帳號的比例（0～1）：平等模式以票數、自由模式以 In 幣計算；沒有勝出選項時為 null</summary>
        public double? WinnerNewAccountShare { get; init; }

        /// <summary>投入的 In 幣中虛擬 In 幣的比例（0～1）；沒有投入 In 幣時為 null</summary>
        public double? VirtualShare { get; init; }

        /// <summary>被管理員撤銷的票數（帳號被停權）</summary>
        public int RevokedVotes { get; init; }

        /// <summary>沒有投票時間的舊票數，無法判斷是不是新帳號</summary>
        public int UnknownVotes { get; init; }
    }

    /// <summary>
    /// 新帳號的天數（推薦設定的帳號可信度）
    /// </summary>
    public int NewAccountDays { get; private set; }

    /// <summary>
    /// 追蹤 KPI
    /// </summary>
    public List<KpiCardViewModel> Cards { get; private set; } = [];

    /// <summary>
    /// 追蹤人數成長圖
    /// </summary>
    public ChartPanelViewModel FollowChart { get; private set; }

    /// <summary>
    /// 投票參與圖
    /// </summary>
    public ChartPanelViewModel VotingChart { get; private set; }

    /// <summary>
    /// 最近的投票
    /// </summary>
    public List<VotingRow> Votings { get; private set; } = [];

    /// <summary>
    /// 載入讀者與互動
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var me = UserId;
        await LoadFollowsAsync(me, cancellationToken);
        await LoadVotingsAsync(me, cancellationToken);
    }

    private async Task LoadFollowsAsync(string me, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var dates = DashboardSeries.Dates(today.AddDays(-Days + 1), today);
        var start = dates[0].ToDateTime(TimeOnly.MinValue);

        // 追蹤創作者本人或任一部作品
        var follows = context.Follows.Where(f => f.ProfileID == me || f.Novel!.ProfileID == me);

        var creatorFollowers = await context.Follows.CountAsync(f => f.ProfileID == me, cancellationToken);
        var novelFollows = await context.Follows.CountAsync(f => f.Novel!.ProfileID == me, cancellationToken);
        var before = await follows.CountAsync(f => f.UpdateTime < start, cancellationToken);
        var recent = await follows
            .Where(f => f.UpdateTime >= start)
            .Select(f => f.UpdateTime)
            .ToListAsync(cancellationToken);

        var daily = dates.Select(d => (decimal)recent.Count(t => DateOnly.FromDateTime(t) == d)).ToList();
        var cumulative = new List<decimal>();
        var running = (decimal)before;
        foreach (var count in daily)
        {
            running += count;
            cumulative.Add(running);
        }

        Cards =
        [
            new KpiCardViewModel { Label = "追蹤我的讀者", Value = creatorFollowers, Icon = "fa-user-group" },
            new KpiCardViewModel { Label = "作品被追蹤", Value = novelFollows, Icon = "fa-bookmark" },
            new KpiCardViewModel
            {
                Label = $"{Days} 天新追蹤",
                Value = daily.Sum(),
                Icon = "fa-arrow-trend-up",
                ChangePercent = DataAccess.Services.DashboardMetrics.ChangePercent(running, before),
                ComparisonLabel = $"總追蹤數與 {Days} 天前相比",
            },
        ];

        FollowChart = new ChartPanelViewModel
        {
            Title = "追蹤人數成長",
            Subtitle = "追蹤創作者與作品的合計",
            Config = new ChartConfigViewModel
            {
                Type = "bar",
                Labels = DashboardSeries.Labels(dates),
                YTitle = "每日新追蹤",
                Y1Title = "累計",
                Datasets = running == 0 ? [] :
                [
                    new ChartDatasetViewModel { Label = "每日新追蹤", Data = daily, ColorIndex = 1 },
                    new ChartDatasetViewModel { Label = "累計追蹤", Data = cumulative, ColorIndex = 0, Type = "line", YAxisId = "y1" },
                ],
            },
        };
    }

    private async Task LoadVotingsAsync(string me, CancellationToken cancellationToken)
    {
        var votings = await context.Votings
            .WhereReadable(new ContentViewer(me), DateTime.UtcNow)
            .WhereCommentNotBlocked()
            .Where(v => v.Episode!.Novel!.ProfileID == me)
            .OrderByDescending(v => v.CreateTime)
            .Take(VotingCount)
            .Select(v => new
            {
                v.VotingID,
                v.Title,
                v.Policy,
                v.End,
                v.CreateTime,
                v.TotalNumber,
                v.TotalCoins,
                v.EpisodeID,
                EpisodeTitle = v.Episode!.Title,
                NovelTitle = v.Episode!.Novel!.Title,
                // 被撤銷的票不算票數
                Options = v.NormalOptions!
                    .Select(o => new { o.NormalOptionID, o.Content, o.TotalCoins, Votes = o.Votes!.Count(x => x.RevokedAt == null) })
                    .ToList(),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 票的來源（Issue #327）：只算比例，不帶出投票者
        NewAccountDays = (await recommendationSettings.GetActiveAsync(cancellationToken)).Settings.TrustMinAccountAgeDays;
        var votingIds = votings.Select(v => v.VotingID).ToList();
        var sources = (await (
                from vote in context.Votes
                join profile in context.Profiles on vote.OwnerID equals profile.ProfileID
                where vote.NormalOptionID != null && votingIds.Contains(vote.NormalOption!.VotingID)
                select new
                {
                    vote.NormalOption!.VotingID,
                    Source = new VoteSource(
                        vote.NormalOptionID!.Value,
                        vote.Value,
                        vote.CoinType,
                        vote.CreatedAt,
                        vote.RevokedAt != null,
                        profile.EnrollmentDate),
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.VotingID, x => x.Source);
        var localUtcOffset = TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

        Votings = votings
            .Select(v =>
            {
                // 平等模式每票價值相同，看票數；自由模式看投入的 In 幣。平手時列表只顯示第一個
                var leader = VotingOutcome.GetLeaders(
                        v.Policy,
                        v.Options.Select(o => new OptionTally(o.NormalOptionID, o.Content, o.Votes, o.TotalCoins)))
                    .FirstOrDefault();
                var hasWinner = leader != null;
                var stats = SummarizeSources(
                    sources[v.VotingID], v.Policy, leader?.OptionId, NewAccountDays, localUtcOffset);

                return new VotingRow
                {
                    NewAccountShare = stats.NewAccountShare,
                    WinnerNewAccountShare = stats.WinnerNewAccountShare,
                    VirtualShare = stats.VirtualShare,
                    RevokedVotes = stats.RevokedVotes,
                    UnknownVotes = stats.UnknownVotes,
                    VotingId = v.VotingID,
                    Title = v.Title,
                    NovelTitle = v.NovelTitle,
                    EpisodeId = v.EpisodeID,
                    EpisodeTitle = v.EpisodeTitle,
                    Policy = v.Policy,
                    End = v.End,
                    CreateTime = v.CreateTime,
                    Participants = v.TotalNumber,
                    Coins = v.TotalCoins,
                    Winner = hasWinner ? leader.Content : null,
                };
            })
            .ToList();

        var chronological = Votings.AsEnumerable().Reverse().ToList();
        VotingChart = new ChartPanelViewModel
        {
            Title = "投票參與",
            Subtitle = $"最近 {VotingCount} 次投票",
            Config = new ChartConfigViewModel
            {
                Type = "bar",
                Labels = chronological.Select(v => $"{v.CreateTime:MM/dd} {v.Title}").ToList(),
                YTitle = "參與人數",
                Y1Title = "投入 In 幣",
                Datasets = chronological.Count == 0 ? [] :
                [
                    new ChartDatasetViewModel { Label = "參與人數", Data = chronological.Select(v => (decimal)v.Participants).ToList(), ColorIndex = 1 },
                    new ChartDatasetViewModel { Label = "投入 In 幣", Data = chronological.Select(v => v.Coins).ToList(), ColorIndex = 0, Type = "line", YAxisId = "y1" },
                ],
            },
        };
    }
}
