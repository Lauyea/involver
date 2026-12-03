#nullable enable

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Models.ViewModels;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <inheritdoc />
/// <remarks>
/// 稀有度 = 擁有人數 ÷ 使用者數。使用者數以 Profile 計算：Profile 在完成 Email 驗證或外部登入時才建立，
/// 也就是「至少登入過一次的使用者」，沒驗證完成的註冊不算。
/// </remarks>
public class AchievementProfileService(ApplicationDbContext context) : IAchievementProfileService
{
    /// <inheritdoc />
    public async Task<ProfileAchievementsViewModel> GetUnlockedAsync(
        string profileId,
        AchievementCategory? category,
        AchievementSort sort,
        CancellationToken cancellationToken = default)
    {
        var unlocked = await GetUnlockedItemsAsync(profileId, cancellationToken);

        var items = unlocked
            .Where(i => category is null || i.Category == category)
            .ToList();

        return new ProfileAchievementsViewModel
        {
            Items = Sort(items, sort),
            UnlockedCount = unlocked.Count,
            TotalRewarded = unlocked.Sum(i => i.RewardedCoins),
            Rarest = Sort(unlocked, AchievementSort.Rarest).Take(IAchievementProfileService.RarestCount).ToList(),
            Categories = unlocked
                .GroupBy(i => i.Category)
                .OrderBy(g => g.Key)
                .Select(g => new AchievementCategoryFilter(g.Key, g.Count()))
                .ToList(),
            SelectedCategory = category,
            Sort = sort,
        };
    }

    /// <inheritdoc />
    public async Task<AchievementGiveawayViewModel?> TakePendingGiveawayAsync(string profileId, CancellationToken cancellationToken = default)
    {
        // 先標記已讀再顯示：同時開兩個分頁時只有一個會顯示對話框
        var marked = await context.Notifications
            .Where(n => n.ProfileID == profileId && n.Type == NotificationType.AchievementGiveaway && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), cancellationToken);
        if (marked == 0)
        {
            return null;
        }

        var unlocked = await GetUnlockedItemsAsync(profileId, cancellationToken);
        if (unlocked.Count == 0)
        {
            return null;
        }

        return new AchievementGiveawayViewModel
        {
            ProfileId = profileId,
            UnlockedCount = unlocked.Count,
            TotalRewarded = unlocked.Sum(i => i.RewardedCoins),
            Highlights = Sort(unlocked, AchievementSort.Tier).Take(IAchievementProfileService.GiveawayHighlightCount).ToList(),
        };
    }

    /// <summary>
    /// 使用者已解鎖的成就與稀有度
    /// </summary>
    private async Task<List<UnlockedAchievementItem>> GetUnlockedItemsAsync(string profileId, CancellationToken cancellationToken)
    {
        var owned = await context.Set<ProfileAchievement>()
            .Where(pa => pa.ProfileID == profileId)
            .Select(pa => new
            {
                pa.AchievementID,
                pa.AchieveDate,
                pa.RewardedCoins,
                pa.Achievement!.Title,
                pa.Achievement.Content,
                pa.Achievement.Category,
                pa.Achievement.Tier,
                pa.Achievement.Icon,
                pa.Achievement.IsHidden,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (owned.Count == 0)
        {
            return [];
        }

        var ids = owned.Select(o => o.AchievementID).ToList();
        var ownerCounts = await context.Set<ProfileAchievement>()
            .Where(pa => ids.Contains(pa.AchievementID))
            .GroupBy(pa => pa.AchievementID)
            .Select(g => new { AchievementID = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.AchievementID, g => g.Count, cancellationToken);
        var userCount = Math.Max(await context.Profiles.CountAsync(cancellationToken), 1);

        return owned
            .Select(o => new UnlockedAchievementItem
            {
                Title = o.Title,
                Description = o.Content ?? string.Empty,
                Category = o.Category,
                Tier = o.Tier,
                Icon = UnlockedAchievementItem.NormalizeIcon(o.Icon),
                IsHidden = o.IsHidden,
                UnlockedAt = o.AchieveDate,
                RewardedCoins = o.RewardedCoins,
                RarityPercent = Math.Min(100, ownerCounts.GetValueOrDefault(o.AchievementID) * 100.0 / userCount),
            })
            .ToList();
    }

    /// <summary>
    /// 依排序方式排列；同分時最近解鎖的在前
    /// </summary>
    private static List<UnlockedAchievementItem> Sort(IEnumerable<UnlockedAchievementItem> items, AchievementSort sort) => sort switch
    {
        AchievementSort.Rarest => items
            .OrderBy(i => i.RarityPercent)
            .ThenByDescending(i => i.Tier)
            .ThenByDescending(i => i.UnlockedAt)
            .ToList(),
        AchievementSort.Tier => items
            .OrderByDescending(i => i.Tier)
            .ThenByDescending(i => i.UnlockedAt)
            .ToList(),
        _ => items
            .OrderByDescending(i => i.UnlockedAt)
            .ThenByDescending(i => i.Tier)
            .ToList(),
    };
}
