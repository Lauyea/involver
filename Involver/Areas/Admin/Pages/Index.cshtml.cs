using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.Dashboard;
using DataAccess.Models.Monitoring;
using DataAccess.Services;
using DataAccess.Services.Abuse;

using Involver.Authorization.Admin;
using Involver.Models.ViewModels.Dashboard;
using Involver.Services.Admin;
using Involver.Services.Recommendations;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages;

/// <summary>
/// A-1 總覽：核心指標、KPI 卡片（含目標進度）、每日趨勢與待處理數量
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="authorizationService">授權服務（決定待處理項目能否點進去）</param>
/// <param name="recommendationSettings">推薦設定（異常警示的門檻）</param>
/// <param name="anomalyService">短時間暴增的作品</param>
[Authorize(Policy = AdminPolicies.Access)]
public class IndexModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    IRecommendationSettingsService recommendationSettings,
    IRecommendationAnomalyService anomalyService) : AdminPageModel
{
    /// <summary>
    /// 待處理的項目
    /// </summary>
    /// <param name="Label">名稱</param>
    /// <param name="Count">數量</param>
    /// <param name="Url">處理頁面；沒有權限時為 null</param>
    /// <param name="Icon">Font Awesome 圖示</param>
    public record PendingItem(string Label, int Count, string Url, string Icon);

    /// <summary>
    /// 核心指標（讀者參與創作）
    /// </summary>
    public List<KpiCardViewModel> CoreMetrics { get; private set; } = [];

    /// <summary>
    /// 飛輪指標（Issue #294），依核心圈的順序：章節附投票 → 閱讀到投票 → 完成循環 → 投票後回訪，最後是讀者轉作者
    /// </summary>
    public List<KpiCardViewModel> FlywheelMetrics { get; private set; } = [];

    /// <summary>
    /// 一般 KPI 卡片
    /// </summary>
    public List<KpiCardViewModel> Cards { get; private set; } = [];

    /// <summary>
    /// 每日瀏覽趨勢
    /// </summary>
    public ChartPanelViewModel ViewsChart { get; private set; }

    /// <summary>
    /// 每日註冊與活躍用戶趨勢
    /// </summary>
    public ChartPanelViewModel UsersChart { get; private set; }

    /// <summary>
    /// 待處理數量
    /// </summary>
    public List<PendingItem> PendingItems { get; private set; } = [];

    /// <summary>
    /// 最新一筆快照的日期；還沒有快照時為 null
    /// </summary>
    public DateOnly? LatestSnapshotDate { get; private set; }

    /// <summary>
    /// 載入總覽
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var utcNow = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        // 比較需要往前多抓一段期間的快照
        var since = today.AddDays(-(Days * 2) - 1);
        var snapshots = await context.DailySiteStats
            .Where(s => s.Date >= since)
            .OrderBy(s => s.Date)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        LatestSnapshotDate = snapshots.LastOrDefault()?.Date;

        // 存量指標和「期間開始那天」的快照比較
        DailySiteStat SnapshotOn(DateOnly date) => snapshots.LastOrDefault(s => s.Date <= date && s.Date > date.AddDays(-3));
        var periodStart = SnapshotOn(today.AddDays(-Days));

        var targets = await KpiTargetPeriods.GetCurrentAsync(context, today, cancellationToken);

        await LoadCoreMetricsAsync(now, utcNow, today, SnapshotOn, targets, cancellationToken);
        await LoadFlywheelAsync(now, utcNow, today, SnapshotOn, targets, cancellationToken);
        await LoadCardsAsync(now, today, snapshots, periodStart, targets, cancellationToken);
        BuildCharts(today, snapshots);
        await LoadPendingItemsAsync(cancellationToken);
    }

    private async Task LoadCoreMetricsAsync(
        DateTime now,
        DateTime utcNow,
        DateOnly today,
        Func<DateOnly, DailySiteStat> snapshotOn,
        Dictionary<KpiMetric, KpiTarget> targets,
        CancellationToken cancellationToken)
    {
        // 核心指標的期間固定（每週、每月），和上一個同長度的期間比較
        var weeklyVoters = await DashboardMetrics.CountVotersAsync(
            context, utcNow.AddDays(-DashboardMetrics.WeeklyDays), utcNow, cancellationToken);
        var payingSupporters = await DashboardMetrics.CountPayingSupportersAsync(
            context, utcNow.AddDays(-DashboardMetrics.MonthlyDays), utcNow, cancellationToken);
        var activeCreators = await DashboardMetrics.CountActiveCreatorsAsync(
            context, now.AddDays(-DashboardMetrics.MonthlyDays), now, cancellationToken);

        var lastWeek = snapshotOn(today.AddDays(-DashboardMetrics.WeeklyDays));
        var lastMonth = snapshotOn(today.AddDays(-DashboardMetrics.MonthlyDays));

        CoreMetrics =
        [
            Card(KpiMetric.WeeklyVoters, "每週參與投票的讀者", weeklyVoters, lastWeek?.WeeklyVoters, "與上週相比", "fa-check-to-slot", targets, isCore: true, hint: "近 7 天投票的不重複讀者，含免費投票"),
            Card(KpiMetric.MonthlyPayingSupporters, "每月付費支持的讀者", payingSupporters, lastMonth?.MonthlyPayingSupporters, "與上月相比", "fa-hand-holding-heart", targets, isCore: true, hint: "近 30 天以實體 In 幣投票或贊助"),
            Card(KpiMetric.MonthlyActiveCreators, "每月有更新的創作者", activeCreators, lastMonth?.MonthlyActiveCreators, "與上月相比", "fa-pen-nib", targets, isCore: true, hint: "近 30 天更新章節或發表文章"),
        ];
    }

    /// <summary>
    /// 載入飛輪指標（Issue #294）：本週即時計算，和 7 天前那天的每日快照比較
    /// </summary>
    /// <param name="now">現在的伺服器時間</param>
    /// <param name="utcNow">現在的 UTC 時間</param>
    /// <param name="today">今天</param>
    /// <param name="snapshotOn">取某天（含前兩天內）的快照</param>
    /// <param name="targets">目前適用的 KPI 目標</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task LoadFlywheelAsync(
        DateTime now,
        DateTime utcNow,
        DateOnly today,
        Func<DateOnly, DailySiteStat> snapshotOn,
        Dictionary<KpiMetric, KpiTarget> targets,
        CancellationToken cancellationToken)
    {
        // 本週即時計算，和 7 天前那天的快照（截至那天的近 7 天）比較
        var current = await FlywheelSnapshot.CalculateAsync(context, utcNow, now, TimeZoneInfo.Local, cancellationToken);
        var lastWeekStat = snapshotOn(today.AddDays(-DashboardMetrics.WeeklyDays));
        var lastWeek = lastWeekStat == null ? null : FlywheelSnapshot.FromStat(lastWeekStat);
        const string compare = "與上週相比";

        FlywheelMetrics =
        [
            RatioCard(KpiMetric.VotingEpisodeRate, "1. 章節附投票", current.VotingEpisodes, lastWeek?.VotingEpisodes, compare, "fa-square-poll-vertical", targets,
                $"近 7 天發布 {current.VotingEpisodes.Denominator:N0} 章，{current.VotingEpisodes.Numerator:N0} 章附投票"),
            RatioCard(KpiMetric.ReadToVoteRate, "2. 閱讀到投票", current.ReadToVote, lastWeek?.ReadToVote, compare, "fa-book-open-reader", targets,
                $"近 7 天讀到有投票章節結尾 {current.ReadToVote.Denominator:N0} 人次，{current.ReadToVote.Numerator:N0} 人次投了票"),
            Card(KpiMetric.WeeklyCompletedLoops, "3. 完成的互動循環", current.CompletedLoops, lastWeek?.CompletedLoops, compare, "fa-rotate", targets,
                isCore: true, hint: "近 7 天發布、作者標記依投票結果寫成的章節", labelTooltip: "北極星指標"),
            RatioCard(KpiMetric.ReturnAfterVoteRate, "4. 投票後回訪", current.ReturnAfterVote, lastWeek?.ReturnAfterVote, compare, "fa-arrow-rotate-left", targets,
                $"下一集在 8～14 天前發布的循環：{current.ReturnAfterVote.Denominator:N0} 位投票者，{current.ReturnAfterVote.Numerator:N0} 位在 7 天內讀了下一集"),
            Card(KpiMetric.MonthlyReaderToCreators, "讀者轉作者", current.ReaderToCreators.Numerator, lastWeek?.ReaderToCreators.Numerator, compare, "fa-user-pen", targets,
                hint: $"近 30 天第一次發布作品的 {current.ReaderToCreators.Denominator:N0} 位會員中，之前有閱讀或投票紀錄的人數"),
            Card(KpiMetric.WeeklyShareVisitors, "分享帶進的讀者", current.Sharing.Visitors, lastWeek?.Sharing.Visitors, compare, "fa-share-nodes", targets,
                hint: ShareHint(current.Sharing)),
        ];
    }

    /// <summary>
    /// 分享圈卡片的說明（Issue #298）：分享次數、其中未登入的新讀者，以及每次分享帶進幾位讀者
    /// </summary>
    /// <param name="sharing">近 7 天的分享數字</param>
    /// <returns>說明文字</returns>
    private static string ShareHint(ShareCounts sharing)
    {
        var perShare = sharing.VisitorsPerShare is { } value ? $"，每次分享帶進 {value:0.##} 位" : string.Empty;
        return $"近 7 天分享 {sharing.Shares:N0} 次，從分享連結進來 {sharing.Visitors:N0} 位（未登入 {sharing.AnonymousVisitors:N0} 位）{perShare}";
    }

    private async Task LoadCardsAsync(
        DateTime now,
        DateOnly today,
        List<DailySiteStat> snapshots,
        DailySiteStat periodStart,
        Dictionary<KpiMetric, KpiTarget> targets,
        CancellationToken cancellationToken)
    {
        var profiles = context.Profiles.AsNoTracking();
        // 沒有用戶管理權限時，總用戶卡片不加連結（點了會 403）
        var canUsers = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Users)).Succeeded;
        var compare = $"與 {Days} 天前相比";

        var totalUsers = await profiles.CountAsync(cancellationToken);
        var periodFrom = now.AddDays(-Days);
        var newUsers = await profiles.CountAsync(p => p.EnrollmentDate >= periodFrom, cancellationToken);
        var previousNewUsers = await profiles.CountAsync(
            p => p.EnrollmentDate >= periodFrom.AddDays(-Days) && p.EnrollmentDate < periodFrom, cancellationToken);
        // 新註冊的目標是整個月、季或年的累計，進度要從目標期間的第一天算起，不能用畫面選的天數
        var newUsersInTargetPeriod = 0;
        if (targets.TryGetValue(KpiMetric.NewUsers, out var newUsersTarget))
        {
            var targetFrom = newUsersTarget.PeriodStart.ToDateTime(TimeOnly.MinValue);
            newUsersInTargetPeriod = await profiles.CountAsync(p => p.EnrollmentDate >= targetFrom, cancellationToken);
        }

        var monthlyActive = await profiles.CountAsync(
            p => p.LastTimeLogin >= now.AddDays(-DashboardMetrics.MonthlyDays), cancellationToken);
        var prime = await profiles.CountAsync(p => p.Prime, cancellationToken);
        var professional = await profiles.CountAsync(p => p.Professional, cancellationToken);
        var novels = await context.Novels.CountAsync(n => !n.IsDeleted, cancellationToken);
        var articles = await context.Articles.CountAsync(a => !a.IsDeleted && a.Type == ArticleType.General, cancellationToken);

        // DAU 用最近一天完整的快照；還沒有快照時退回今天到目前為止的登入數
        var latest = snapshots.LastOrDefault(s => s.Date < today);
        var dailyActive = latest?.DailyActiveUsers
            ?? await profiles.CountAsync(p => p.LastTimeLogin >= now.Date, cancellationToken);
        var previousDaily = latest == null
            ? null
            : snapshots.LastOrDefault(s => s.Date <= latest.Date.AddDays(-Days))?.DailyActiveUsers;

        Cards =
        [
            Card(KpiMetric.TotalUsers, "總用戶", totalUsers, periodStart?.TotalUsers, compare, "fa-users", targets, url: canUsers ? Url.Page("/Users/Index") : null),
            Card(KpiMetric.NewUsers, $"{Days} 日新註冊", newUsers, previousNewUsers, $"與前 {Days} 天相比", "fa-user-plus", targets,
                hint: newUsersTarget == null ? null : $"{KpiTargetPeriods.GetLabel(newUsersTarget.Period, newUsersTarget.PeriodStart)} 到目前為止 {newUsersInTargetPeriod:N0} 人",
                targetValue: newUsersInTargetPeriod),
            Card(KpiMetric.DailyActiveUsers, "DAU", dailyActive, previousDaily, compare, "fa-user-clock", targets,
                hint: latest == null ? "今天到目前為止（依最後登入時間）" : $"{latest.Date:MM/dd} 登入的用戶",
                labelTooltip: "每日活躍用戶（Daily Active Users）"),
            Card(KpiMetric.MonthlyActiveUsers, "MAU", monthlyActive, periodStart?.MonthlyActiveUsers, compare, "fa-calendar-check", targets,
                hint: "近 30 天有登入",
                labelTooltip: "每月活躍用戶（Monthly Active Users）"),
            Card(KpiMetric.PrimeUsers, "Prime 會員", prime, periodStart?.PrimeUsers, compare, "fa-crown", targets),
            Card(KpiMetric.ProfessionalUsers, "特約作家", professional, periodStart?.ProfessionalUsers, compare, "fa-feather", targets),
            Card(KpiMetric.Novels, "作品數", novels, periodStart?.Novels, compare, "fa-book", targets),
            Card(KpiMetric.Articles, "文章數", articles, periodStart?.Articles, compare, "fa-newspaper", targets),
        ];
    }

    private void BuildCharts(DateOnly today, List<DailySiteStat> snapshots)
    {
        var dates = DashboardSeries.Dates(today.AddDays(-Days), today.AddDays(-1));
        var labels = DashboardSeries.Labels(dates);

        ViewsChart = new ChartPanelViewModel
        {
            Title = "每日瀏覽",
            Subtitle = "作品與文章的瀏覽數",
            EmptyText = "每日快照開始寫入後才會有趨勢資料",
            Config = new ChartConfigViewModel
            {
                Type = "bar",
                Labels = labels,
                Datasets = snapshots.Count == 0 ? [] :
                [
                    new ChartDatasetViewModel { Label = "瀏覽數", Data = DashboardSeries.Values(snapshots, dates, s => s.Views), ColorIndex = 0 },
                ],
            },
        };

        UsersChart = new ChartPanelViewModel
        {
            Title = "每日註冊與活躍用戶",
            EmptyText = "每日快照開始寫入後才會有趨勢資料",
            Config = new ChartConfigViewModel
            {
                Type = "line",
                Labels = labels,
                Datasets = snapshots.Count == 0 ? [] :
                [
                    new ChartDatasetViewModel { Label = "新註冊", Data = DashboardSeries.Values(snapshots, dates, s => s.NewUsers), ColorIndex = 1 },
                    new ChartDatasetViewModel { Label = "DAU", Data = DashboardSeries.Values(snapshots, dates, s => s.DailyActiveUsers), ColorIndex = 2 },
                ],
            },
        };
    }

    private async Task LoadPendingItemsAsync(CancellationToken cancellationToken)
    {
        var pendingTags = await context.Tags.CountAsync(t => t.Status == TagStatus.Pending, cancellationToken);
        var pendingFeedbacks = await context.Articles.CountAsync(
            a => a.Type == ArticleType.Feedback && !a.IsDeleted && a.Accept == null, cancellationToken);
        var blocked = await context.Novels.CountAsync(n => n.Block && !n.IsDeleted, cancellationToken)
            + await context.Articles.CountAsync(a => a.Block && !a.IsDeleted, cancellationToken)
            + await context.Comments.CountAsync(c => c.Block, cancellationToken);

        var canTags = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Tags)).Succeeded;
        var canUsers = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Users)).Succeeded;
        var canContent = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Content)).Succeeded;
        var isAdministrator = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Administrators)).Succeeded;

        var settings = (await recommendationSettings.GetActiveAsync(cancellationToken)).Settings;
        var spikes = await anomalyService.GetSpikesAsync(settings, DateTime.Now, cancellationToken);
        // 可疑帳號只算還沒封鎖的，處理完就不再列為待處理（Issue #327）
        var suspects = (await new AbuseAnomalyDetector(context).DetectAsync(settings, DateTime.UtcNow, DateTime.Now, cancellationToken)).OpenSuspectCount;

        PendingItems =
        [
            new("待審標籤", pendingTags, canTags ? Url.Page("/Tags/Index") : null, "fa-tags"),
            new("未處理的意見回饋", pendingFeedbacks, Url.Page("/Feedbacks/Index", new { area = "" }), "fa-comment-dots"),
            new("被封鎖的內容", blocked, canContent ? Url.Page("/ContentStats/Index") + "#blocked" : null, "fa-ban"),
            new("讀者短時間暴增", spikes.Count, isAdministrator ? Url.Page("/Recommendations/Index") + "#spikes" : null, "fa-triangle-exclamation"),
            new("可疑帳號", suspects, canUsers ? Url.Page("/Users/Suspicious") : null, "fa-user-secret"),
        ];

        // 重要事件只有 *Administrators 看得到，其他管理角色不顯示這一項
        if (isAdministrator)
        {
            var openEvents = await context.ImportantEvents.CountAsync(e => e.Status == ImportantEventStatus.Open, cancellationToken);
            PendingItems.Add(new("未處理的重要事件", openEvents, Url.Page("/Events/Index"), "fa-bug"));
        }
    }

    /// <summary>
    /// 比例類指標的卡片：顯示百分比，分母為 0 時顯示「—」，和上一期的百分比比較
    /// </summary>
    private static KpiCardViewModel RatioCard(
        KpiMetric metric,
        string label,
        MetricRatio ratio,
        MetricRatio? previous,
        string comparisonLabel,
        string icon,
        Dictionary<KpiMetric, KpiTarget> targets,
        string hint)
    {
        var value = ratio.Percent ?? 0;
        return new KpiCardViewModel
        {
            Label = label,
            Value = value,
            ValueText = ratio.Percent == null ? "—" : null,
            Format = "0.#",
            Suffix = "%",
            ChangePercent = ratio.Percent == null ? null : DashboardMetrics.ChangePercent(value, previous?.Percent),
            ComparisonLabel = comparisonLabel,
            Icon = icon,
            Hint = hint,
            Target = ratio.Percent == null ? null : KpiTargetPeriods.ToProgress(targets.GetValueOrDefault(metric), value),
        };
    }

    /// <summary>
    /// 一般指標的卡片
    /// </summary>
    /// <param name="metric">指標，用來找目標</param>
    /// <param name="label">名稱</param>
    /// <param name="value">目前的值</param>
    /// <param name="previous">上一期的值；沒有時為 null</param>
    /// <param name="comparisonLabel">比較的說明</param>
    /// <param name="icon">Font Awesome 圖示</param>
    /// <param name="targets">目前適用的 KPI 目標</param>
    /// <param name="isCore">是否為核心指標</param>
    /// <param name="hint">說明文字</param>
    /// <param name="url">點擊後前往的頁面</param>
    /// <param name="labelTooltip">名稱的提示</param>
    /// <param name="targetValue">計算目標進度用的值；和 <paramref name="value"/> 的期間不同時才需要</param>
    /// <returns>卡片</returns>
    private static KpiCardViewModel Card(
        KpiMetric metric,
        string label,
        decimal value,
        decimal? previous,
        string comparisonLabel,
        string icon,
        Dictionary<KpiMetric, KpiTarget> targets,
        bool isCore = false,
        string hint = null,
        string url = null,
        string labelTooltip = null,
        decimal? targetValue = null)
    {
        return new KpiCardViewModel
        {
            Label = label,
            LabelTooltip = labelTooltip,
            Value = value,
            ChangePercent = DashboardMetrics.ChangePercent(value, previous),
            ComparisonLabel = comparisonLabel,
            Icon = icon,
            IsCore = isCore,
            Hint = hint,
            Url = url,
            Target = KpiTargetPeriods.ToProgress(targets.GetValueOrDefault(metric), targetValue ?? value),
        };
    }
}
