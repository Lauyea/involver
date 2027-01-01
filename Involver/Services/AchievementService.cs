#nullable enable

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.StatisticalData;

using Involver.Common;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 成就的評估與發放。成就的內容（名稱、條件、門檻）都在資料庫，這裡只依指標計算是否達到門檻。
/// </summary>
public class AchievementService(
    ApplicationDbContext context,
    ICoinService coinService,
    IAchievementMetricCalculator metricCalculator) : IAchievementService
{
    /// <inheritdoc />
    public async Task<List<Toast>> EvaluateAsync(string? profileId, IReadOnlyCollection<AchievementMetric> metrics, CancellationToken cancellationToken = default)
    {
        List<Toast> toasts = [];
        if (string.IsNullOrEmpty(profileId) || metrics.Count == 0)
        {
            return toasts;
        }

        // 全收集成就要等其他新手成就都處理完才判斷，所以分開評估
        var requested = metrics
            .Where(m => m is not AchievementMetric.Manual and not AchievementMetric.StarterSet)
            .Distinct()
            .ToList();

        var unlockedStarter = false;
        if (requested.Count > 0)
        {
            var unlocked = await UnlockEligibleAsync(profileId, requested, withReward: true, achievementIds: null, byAdmin: false, cancellationToken);
            toasts.AddRange(unlocked.Select(u => u.Toast));
            unlockedStarter = unlocked.Any(u => u.Achievement.Category == AchievementCategory.Starter);
        }

        if (unlockedStarter || metrics.Contains(AchievementMetric.StarterSet))
        {
            var unlocked = await UnlockEligibleAsync(profileId, [AchievementMetric.StarterSet], withReward: true, achievementIds: null, byAdmin: false, cancellationToken);
            toasts.AddRange(unlocked.Select(u => u.Toast));
        }

        return toasts;
    }

    /// <inheritdoc />
    public async Task<Toast?> GrantAsync(string profileId, int achievementId, bool withReward, CancellationToken cancellationToken = default)
    {
        var achievement = await context.Achievements
            .Where(a => a.AchievementID == achievementId)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (achievement is null
            || !await context.Profiles.AnyAsync(p => p.ProfileID == profileId, cancellationToken))
        {
            return null;
        }

        var existing = await context.Set<ProfileAchievement>()
            .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
            .Where(pa => pa.ProfileID == profileId && pa.AchievementID == achievementId)
            .Select(pa => new { pa.RevokedAt, pa.RewardedCoins })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is { RevokedAt: null })
        {
            return null;
        }

        // 撤回時不收回虛擬 In 幣，所以領過的不再發放
        var shouldReward = withReward
            && existing is not { RewardedCoins: > 0 }
            && (await GetRewardedIdsAsync(profileId, [achievement], cancellationToken)).Count == 0;

        return existing is null
            ? await UnlockAsync(profileId, achievement, shouldReward, byAdmin: true, cancellationToken)
            : await RestoreAsync(profileId, achievement, shouldReward, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<List<Toast>> BackfillAsync(string profileId, IReadOnlyCollection<int>? achievementIds, bool withReward, CancellationToken cancellationToken = default)
    {
        // 全收集成就要等其他新手成就都處理完才判斷
        var metrics = AchievementTriggers.Backfill.Where(m => m != AchievementMetric.StarterSet).ToList();
        var unlocked = await UnlockEligibleAsync(profileId, metrics, withReward, achievementIds, byAdmin: true, cancellationToken);
        // 只補發特定成就時，若解鎖了新手成就，全收集成就也要一起檢查
        var starterSetIds = unlocked.Any(u => u.Achievement.Category == AchievementCategory.Starter) ? null : achievementIds;
        var starterSet = await UnlockEligibleAsync(profileId, [AchievementMetric.StarterSet], withReward, starterSetIds, byAdmin: true, cancellationToken);

        return [.. unlocked.Select(u => u.Toast), .. starterSet.Select(u => u.Toast)];
    }

    /// <summary>
    /// 找出指定指標中啟用、尚未取得的成就，計算指標數值，解鎖達到門檻的成就。管理者撤回過的不再解鎖
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="metrics">要評估的指標（依呼叫端的順序發放）</param>
    /// <param name="withReward">是否發放虛擬 In 幣</param>
    /// <param name="achievementIds">只評估這些成就；null 時評估指標下的所有成就</param>
    /// <param name="byAdmin">是否為管理員補發（獎勵記成 <see cref="CoinTransactionType.AchievementGrantReward"/>）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這次新解鎖的成就與通知</returns>
    private async Task<List<(Achievement Achievement, Toast Toast)>> UnlockEligibleAsync(
        string profileId,
        List<AchievementMetric> metrics,
        bool withReward,
        IReadOnlyCollection<int>? achievementIds,
        bool byAdmin,
        CancellationToken cancellationToken)
    {
        List<(Achievement, Toast)> unlocked = [];

        // 大部分呼叫時成就都已經取得過，先只查還沒取得的，沒有就不必計算指標。
        // 撤回的紀錄也算取得過：管理者撤回後，即使仍符合條件也不再解鎖
        var query = context.Achievements
            .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
            .Where(a => a.IsActive && metrics.Contains(a.Metric))
            .Where(a => !a.ProfileAchievements!.Any(pa => pa.ProfileID == profileId));
        if (achievementIds is not null)
        {
            query = query.Where(a => achievementIds.Contains(a.AchievementID));
        }

        var candidates = await query
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return unlocked;
        }

        if (!await context.Profiles.AnyAsync(p => p.ProfileID == profileId, cancellationToken))
        {
            return unlocked;
        }

        Dictionary<AchievementMetric, long> values = [];
        foreach (var metric in candidates.Select(a => a.Metric).Distinct())
        {
            values[metric] = await metricCalculator.GetValueAsync(profileId, metric, cancellationToken);
        }

        // 門檻至少為 1，避免設成 0 的成就對所有人自動解鎖
        var eligible = candidates
            .Where(a => values[a.Metric] >= Math.Max(a.Threshold, 1))
            .OrderBy(a => metrics.IndexOf(a.Metric))
            .ThenBy(a => a.Threshold)
            .ThenBy(a => a.SortOrder)
            .ToList();
        var rewardedIds = withReward ? await GetRewardedIdsAsync(profileId, eligible, cancellationToken) : [];

        foreach (var achievement in eligible)
        {
            var toast = await UnlockAsync(
                profileId,
                achievement,
                withReward && !rewardedIds.Contains(achievement.AchievementID),
                byAdmin,
                cancellationToken);
            if (toast is not null)
            {
                unlocked.Add((achievement, toast));
            }
        }

        return unlocked;
    }

    /// <summary>
    /// 找出已經領過獎勵的成就，再取得同一個成就時不重複發放。以流水帳為準，因為取得紀錄可能已經刪除（成就重置，或改成只標記之前的撤回）
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="achievements">準備解鎖的成就</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>領過獎勵的成就 ID</returns>
    private async Task<HashSet<int>> GetRewardedIdsAsync(string profileId, List<Achievement> achievements, CancellationToken cancellationToken)
    {
        if (achievements.Count == 0)
        {
            return [];
        }

        var referenceIds = achievements.Select(a => a.AchievementID.ToString()).ToList();
        var rewarded = await context.CoinTransactions
            .Where(t => t.ProfileId == profileId
                && t.ReferenceType == CoinReferenceType.Achievement
                && t.Amount > 0
                && referenceIds.Contains(t.ReferenceId!))
            .Select(t => t.ReferenceId!)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. rewarded.Select(int.Parse)];
    }

    /// <summary>
    /// 解鎖一個成就並發放獎勵。解鎖與發獎勵要一起成功或失敗
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="achievement">成就</param>
    /// <param name="withReward">是否發放虛擬 In 幣</param>
    /// <param name="byAdmin">是否為管理員補發或頒發：獎勵記成 <see cref="CoinTransactionType.AchievementGrantReward"/>，異常偵測不會當成使用者自己大量領獎</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>解鎖通知；同一個成就被併發解鎖、已經取得時為 null</returns>
    private async Task<Toast?> UnlockAsync(string profileId, Achievement achievement, bool withReward, bool byAdmin, CancellationToken cancellationToken)
    {
        // 獎勵依成就設定決定，通知上顯示的金額與實際發放的金額必須一致
        var award = GetAward(achievement, withReward);

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var profileAchievement = new ProfileAchievement
        {
            ProfileID = profileId,
            AchievementID = achievement.AchievementID,
            RewardedCoins = award,
        };
        context.Set<ProfileAchievement>().Add(profileAchievement);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 同一個成就被併發解鎖時，後到的請求會撞到主鍵：已經有人發過，不重複領獎勵
            context.Entry(profileAchievement).State = EntityState.Detached;
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            var alreadyUnlocked = await context.Set<ProfileAchievement>()
                .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
                .AnyAsync(pa => pa.ProfileID == profileId && pa.AchievementID == achievement.AchievementID, cancellationToken);
            if (alreadyUnlocked)
            {
                return null;
            }

            throw;
        }

        await PayAwardAsync(profileId, achievement, award, byAdmin, cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return CreateToast(achievement, award);
    }

    /// <summary>
    /// 恢復管理者撤回的成就：清掉撤回時間，保留原本的取得日期。恢復與發獎勵要一起成功或失敗
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="achievement">成就</param>
    /// <param name="withReward">是否發放虛擬 In 幣；已經領過時由呼叫端傳入 false</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>解鎖通知；同時被別人恢復時為 null</returns>
    private async Task<Toast?> RestoreAsync(string profileId, Achievement achievement, bool withReward, CancellationToken cancellationToken)
    {
        var award = GetAward(achievement, withReward);

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // 條件包含「還在撤回狀態」：兩位管理者同時頒發時只有一個會更新到，獎勵不會發兩次
        var restored = await context.Set<ProfileAchievement>()
            .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
            .Where(pa => pa.ProfileID == profileId && pa.AchievementID == achievement.AchievementID && pa.RevokedAt != null)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(pa => pa.RevokedAt, (DateTime?)null)
                    .SetProperty(pa => pa.RewardedCoins, pa => pa.RewardedCoins + award),
                cancellationToken);
        if (restored == 0)
        {
            return null;
        }

        await PayAwardAsync(profileId, achievement, award, byAdmin: true, cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return CreateToast(achievement, award);
    }

    /// <summary>
    /// 這次要發放的虛擬 In 幣
    /// </summary>
    /// <param name="achievement">成就</param>
    /// <param name="withReward">是否發放</param>
    /// <returns>金額；不發放時為 0</returns>
    private static decimal GetAward(Achievement achievement, bool withReward) =>
        withReward ? Parameters.GetAchievementAward(achievement.Tier, achievement.Reward) : 0;

    /// <summary>
    /// 發放獎勵。經過 CoinService 原子加值並寫入流水帳，不改動追蹤中的 profile 餘額
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="achievement">成就</param>
    /// <param name="award">金額；0 時不做任何事</param>
    /// <param name="byAdmin">是否為管理員補發或頒發</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task PayAwardAsync(string profileId, Achievement achievement, decimal award, bool byAdmin, CancellationToken cancellationToken)
    {
        if (award <= 0)
        {
            return;
        }

        await coinService.AddVirtualCoinsAsync(
            profileId,
            award,
            new CoinTransactionInfo(
                byAdmin ? CoinTransactionType.AchievementGrantReward : CoinTransactionType.AchievementReward,
                CoinReferenceType.Achievement,
                achievement.AchievementID.ToString(),
                Note: achievement.Title),
            cancellationToken);
    }

    /// <summary>
    /// 解鎖通知的內容
    /// </summary>
    /// <param name="achievement">成就</param>
    /// <param name="award">實際發放的虛擬 In 幣</param>
    /// <returns>通知</returns>
    private static Toast CreateToast(Achievement achievement, decimal award) => new()
    {
        Header = achievement.Title,
        Body = achievement.Content ?? string.Empty,
        Award = award,
        Tier = achievement.Tier.ToString().ToLowerInvariant(),
        Icon = achievement.Icon,
    };
}
