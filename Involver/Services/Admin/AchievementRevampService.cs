#nullable enable

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.Dashboard;

using Involver.Models.ViewModels;
using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Services.Admin;

/// <summary>
/// 分批處理全體使用者時要做的事
/// </summary>
public enum AchievementBatchMode
{
    /// <summary>試算：假設已經重置，計算每個人會解鎖幾個成就、發多少幣，不寫入資料庫</summary>
    Preview,

    /// <summary>補發：解鎖已經符合條件、還沒取得的成就</summary>
    Backfill,
}

/// <summary>
/// 成就補發與改版工具：試算、清除改版前的取得紀錄、全員重新評估、建立大放送通知。
/// 每個動作都可以重複執行，不會重複發幣
/// </summary>
public interface IAchievementRevampService
{
    /// <summary>
    /// 改版的分界時間：最早建立的成就的建立時間（改版 migration 執行的時間，資料庫的時鐘）。
    /// 在這之前取得的成就是舊制度的紀錄
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>分界時間；沒有任何成就時為 null</returns>
    Task<DateTime?> GetCutoffAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 列出每個成就在分界時間之前的取得紀錄數（重置會清除的紀錄）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有舊紀錄的成就</returns>
    Task<List<(AchievementResetRow Row, AchievementMetric Metric)>> GetResetPreviewAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 清除分界時間之前的取得紀錄（已發的虛擬 In 幣不收回）。保留的成就維持原本的取得日期。
    /// 管理者撤回的紀錄不清除，否則重新評估時會再解鎖
    /// </summary>
    /// <param name="keepAchievementIds">保留取得紀錄的成就</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清除的紀錄數</returns>
    Task<int> ResetAsync(IReadOnlyCollection<int> keepAchievementIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 處理一批使用者（依使用者 ID 排序）
    /// </summary>
    /// <param name="mode">試算或補發</param>
    /// <param name="achievementId">只處理這個成就；null 時處理全部可補發的成就</param>
    /// <param name="withReward">補發時是否發放虛擬 In 幣</param>
    /// <param name="notify">補發時是否通知使用者</param>
    /// <param name="after">從這個使用者 ID 之後開始；null 時從頭開始</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這一批的結果與下一批的起點</returns>
    Task<AchievementBatchProgress> RunBatchAsync(
        AchievementBatchMode mode,
        int? achievementId,
        bool withReward,
        bool notify,
        string? after,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 為擁有成就、還沒收到大放送通知的使用者建立通知，下次開頁面時顯示大放送對話框
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>建立的通知數</returns>
    Task<int> CreateGiveawayNotificationsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 已經建立的大放送通知數（含已讀）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>通知數</returns>
    Task<int> CountGiveawayNotificationsAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public class AchievementRevampService(
    ApplicationDbContext context,
    IAchievementService achievementService,
    IAchievementMetricCalculator metricCalculator,
    INotificationSetter notificationSetter,
    IAdminAuditService auditService,
    IMemoryCache cache) : IAchievementRevampService
{
    /// <summary>
    /// 每一批處理的使用者數：每人要計算數十個指標，一批不要讓請求逾時
    /// </summary>
    public const int BatchSize = 25;

    /// <summary>
    /// 大放送通知的連結
    /// </summary>
    public const string GiveawayUrl = "/Identity/Profile/Achievements";

    /// <inheritdoc />
    public async Task<DateTime?> GetCutoffAsync(CancellationToken cancellationToken = default) =>
        await context.Achievements.AnyAsync(cancellationToken)
            ? await context.Achievements.MinAsync(a => a.CreatedAt, cancellationToken)
            : null;

    /// <inheritdoc />
    public async Task<List<(AchievementResetRow Row, AchievementMetric Metric)>> GetResetPreviewAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = await GetCutoffAsync(cancellationToken);
        if (cutoff is null)
        {
            return [];
        }

        var rows = await context.Set<ProfileAchievement>()
            .Where(pa => pa.AchieveDate < cutoff.Value)
            .GroupBy(pa => new { pa.AchievementID, pa.Achievement!.Code, pa.Achievement.Title, pa.Achievement.Metric, pa.Achievement.SortOrder })
            .Select(g => new { g.Key.AchievementID, g.Key.Code, g.Key.Title, g.Key.Metric, g.Key.SortOrder, Count = g.Count() })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Code)
            .Select(r => (new AchievementResetRow(r.AchievementID, r.Code, r.Title, r.Count), r.Metric))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<int> ResetAsync(IReadOnlyCollection<int> keepAchievementIds, CancellationToken cancellationToken = default)
    {
        var cutoff = await GetCutoffAsync(cancellationToken);
        if (cutoff is null)
        {
            return 0;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var deleted = await context.Set<ProfileAchievement>()
            .Where(pa => pa.AchieveDate < cutoff.Value && !keepAchievementIds.Contains(pa.AchievementID))
            .ExecuteDeleteAsync(cancellationToken);

        var kept = await context.Achievements
            .Where(a => keepAchievementIds.Contains(a.AchievementID))
            .Select(a => a.Code)
            .ToListAsync(cancellationToken);
        await auditService.AddAsync(
            AdminAuditAction.AchievementsReset,
            AchievementCatalogService.AuditTarget,
            null,
            before: $"分界時間 {cutoff.Value:yyyy-MM-dd HH:mm:ss}",
            after: $"清除 {deleted} 筆取得紀錄，保留：{(kept.Count == 0 ? "無" : string.Join("、", kept))}",
            cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    /// <inheritdoc />
    public async Task<AchievementBatchProgress> RunBatchAsync(
        AchievementBatchMode mode,
        int? achievementId,
        bool withReward,
        bool notify,
        string? after,
        CancellationToken cancellationToken = default)
    {
        var query = context.Profiles.AsQueryable();
        if (!string.IsNullOrEmpty(after))
        {
            query = query.Where(p => string.Compare(p.ProfileID, after) > 0);
        }

        var profileIds = await query
            .OrderBy(p => p.ProfileID)
            .Select(p => p.ProfileID)
            .Take(BatchSize + 1)
            .ToListAsync(cancellationToken);
        var hasMore = profileIds.Count > BatchSize;
        var batch = profileIds.Take(BatchSize).ToList();

        var progress = mode == AchievementBatchMode.Preview
            ? await PreviewBatchAsync(batch, achievementId, cancellationToken)
            : await BackfillBatchAsync(batch, achievementId, withReward, notify, after is null, cancellationToken);

        return progress with { NextCursor = hasMore ? batch[^1] : null };
    }

    /// <inheritdoc />
    public async Task<int> CreateGiveawayNotificationsAsync(CancellationToken cancellationToken = default)
    {
        var profileIds = await context.Profiles
            .Where(p => p.ProfileAchievements!.Any())
            .Where(p => !context.Notifications.Any(n => n.ProfileID == p.ProfileID && n.Type == NotificationType.AchievementGiveaway))
            .Select(p => p.ProfileID)
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        context.Notifications.AddRange(profileIds.Select(id => new Notification
        {
            ProfileID = id,
            Type = NotificationType.AchievementGiveaway,
            Title = "成就大放送：成就系統改版了，依照你在 Involver 的紀錄重新頒發",
            Url = GiveawayUrl,
            CreatedDate = now,
            IsRead = false,
        }));
        await auditService.AddAsync(
            AdminAuditAction.AchievementGiveawayCreated,
            AchievementCatalogService.AuditTarget,
            null,
            after: $"建立 {profileIds.Count} 則大放送通知",
            cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        // 讓剛查過「沒有大放送」的使用者不必等快取過期
        AchievementGiveawayCache.Invalidate(cache);
        return profileIds.Count;
    }

    /// <inheritdoc />
    public Task<int> CountGiveawayNotificationsAsync(CancellationToken cancellationToken = default) =>
        context.Notifications.CountAsync(n => n.Type == NotificationType.AchievementGiveaway, cancellationToken);

    /// <summary>
    /// 補發一批使用者
    /// </summary>
    private async Task<AchievementBatchProgress> BackfillBatchAsync(
        List<string> profileIds,
        int? achievementId,
        bool withReward,
        bool notify,
        bool isFirstBatch,
        CancellationToken cancellationToken)
    {
        int[]? ids = achievementId is { } id ? [id] : null;
        int profilesWithUnlocks = 0, unlocks = 0;
        decimal coins = 0;
        foreach (var profileId in profileIds)
        {
            var toasts = await achievementService.BackfillAsync(profileId, ids, withReward, cancellationToken);
            if (toasts.Count == 0)
            {
                continue;
            }

            profilesWithUnlocks++;
            unlocks += toasts.Count;
            coins += toasts.Sum(t => t.Award);
            if (notify)
            {
                await notificationSetter.ForAchievementsAsync(profileId, toasts, cancellationToken);
            }
        }

        // 第一批一定記錄（代表有人執行了補發），之後只記錄有解鎖的批次
        if (isFirstBatch || unlocks > 0)
        {
            await auditService.AddAsync(
                AdminAuditAction.AchievementsBackfilled,
                AchievementCatalogService.AuditTarget,
                achievementId?.ToString(),
                before: achievementId is null ? "全部可補發的成就" : null,
                after: $"{profileIds.Count} 位使用者，{profilesWithUnlocks} 人解鎖 {unlocks} 個成就，{(withReward ? $"發放 {coins:0} 虛擬 In 幣" : "不發幣")}{(notify ? "，已通知" : string.Empty)}",
                cancellationToken: cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        return new AchievementBatchProgress
        {
            Profiles = profileIds.Count,
            ProfilesWithUnlocks = profilesWithUnlocks,
            Unlocks = unlocks,
            Coins = coins,
        };
    }

    /// <summary>
    /// 試算一批使用者：假設改版前的紀錄已經清除，計算會解鎖的成就與獎勵
    /// </summary>
    private async Task<AchievementBatchProgress> PreviewBatchAsync(List<string> profileIds, int? achievementId, CancellationToken cancellationToken)
    {
        var cutoff = await GetCutoffAsync(cancellationToken) ?? DateTime.MinValue;
        var query = context.Achievements.Where(a => a.IsActive && AchievementTriggers.Backfill.Contains(a.Metric));
        if (achievementId is { } id)
        {
            query = query.Where(a => a.AchievementID == id);
        }

        var achievements = await query.AsNoTracking().ToListAsync(cancellationToken);
        var starterSet = achievements.Where(a => a.Metric == AchievementMetric.StarterSet).ToList();
        var regular = achievements.Except(starterSet).ToList();

        // 改版後取得的紀錄與撤回的紀錄，重置時不會清除：試算時當作已經取得過，不會再解鎖
        var kept = await context.Set<ProfileAchievement>()
            .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
            .Where(pa => profileIds.Contains(pa.ProfileID!) && (pa.AchieveDate >= cutoff || pa.RevokedAt != null))
            .Select(pa => new { pa.ProfileID, pa.AchievementID, pa.Achievement!.Category, IsRevoked = pa.RevokedAt != null })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        int profilesWithUnlocks = 0, unlocks = 0;
        decimal coins = 0;
        foreach (var profileId in profileIds)
        {
            var owned = kept.Where(k => k.ProfileID == profileId).ToList();
            var ownedIds = owned.Select(k => k.AchievementID).ToHashSet();

            Dictionary<AchievementMetric, long> values = [];
            List<Achievement> eligible = [];
            foreach (var achievement in regular.Where(a => !ownedIds.Contains(a.AchievementID)))
            {
                if (!values.TryGetValue(achievement.Metric, out var value))
                {
                    value = await metricCalculator.GetValueAsync(profileId, achievement.Metric, cancellationToken);
                    values[achievement.Metric] = value;
                }

                if (value >= Math.Max(achievement.Threshold, 1))
                {
                    eligible.Add(achievement);
                }
            }

            // 全收集成就看重置後擁有的新手成就數，撤回的不算
            var starters = owned.Count(k => k.Category == AchievementCategory.Starter && !k.IsRevoked)
                + eligible.Count(a => a.Category == AchievementCategory.Starter);
            eligible.AddRange(starterSet.Where(a => !ownedIds.Contains(a.AchievementID) && starters >= Math.Max(a.Threshold, 1)));

            if (eligible.Count == 0)
            {
                continue;
            }

            profilesWithUnlocks++;
            unlocks += eligible.Count;
            coins += eligible.Sum(a => Parameters.GetAchievementAward(a.Tier, a.Reward));
        }

        return new AchievementBatchProgress
        {
            Profiles = profileIds.Count,
            ProfilesWithUnlocks = profilesWithUnlocks,
            Unlocks = unlocks,
            Coins = coins,
        };
    }
}

/// <summary>
/// 「沒有大放送」的快取：每頁都會檢查大放送，沒有的使用者快取一段時間。
/// 建立大放送通知時換一個世代，舊的快取全部失效
/// </summary>
public static class AchievementGiveawayCache
{
    /// <summary>
    /// 世代的快取鍵
    /// </summary>
    private const string GenerationKey = "AchievementGiveaway:Generation";

    /// <summary>
    /// 某位使用者「沒有大放送」的快取鍵
    /// </summary>
    /// <param name="cache">快取</param>
    /// <param name="profileId">使用者 ID</param>
    /// <returns>快取鍵</returns>
    public static string NoneKey(IMemoryCache cache, string profileId) =>
        $"AchievementGiveaway:None:{cache.GetOrCreate(GenerationKey, _ => Guid.NewGuid())}:{profileId}";

    /// <summary>
    /// 讓所有「沒有大放送」的快取失效
    /// </summary>
    /// <param name="cache">快取</param>
    public static void Invalidate(IMemoryCache cache) => cache.Set(GenerationKey, Guid.NewGuid());
}
