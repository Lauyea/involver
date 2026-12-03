using System.Text.Json;

using DataAccess.Data;

using Involver.Common;
using Involver.Services;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Views.Shared.Components.AchievementGiveaway;

/// <summary>
/// 成就大放送：有未讀的大放送通知時，輸出彙總資料，由 site.js 顯示對話框一次。
/// 放在每一頁的版面裡，沒有大放送的使用者會快取一段時間，不必每頁都查資料庫
/// </summary>
public class AchievementGiveawayViewComponent(
    IAchievementProfileService achievementProfileService,
    UserManager<InvolverUser> userManager,
    IMemoryCache cache) : ViewComponent
{
    /// <summary>
    /// 沒有大放送時，多久內不再查詢。大放送最晚在這段時間後出現
    /// </summary>
    private static readonly TimeSpan NoneCacheDuration = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 輸出大放送的資料；未登入、沒有未讀的大放送時不輸出任何內容
    /// </summary>
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var profileId = userManager.GetUserId(UserClaimsPrincipal);
        if (profileId is null)
        {
            return Content(string.Empty);
        }

        var cacheKey = AchievementGiveawayCache.NoneKey(cache, profileId);
        if (cache.TryGetValue(cacheKey, out _))
        {
            return Content(string.Empty);
        }

        var giveaway = await achievementProfileService.TakePendingGiveawayAsync(profileId, HttpContext.RequestAborted);
        if (giveaway is null)
        {
            cache.Set(cacheKey, true, NoneCacheDuration);
            return Content(string.Empty);
        }

        var payload = JsonSerializer.Serialize(new
        {
            count = giveaway.UnlockedCount,
            total = giveaway.TotalRewarded,
            badges = giveaway.Highlights.Select(h => new { title = h.Title, tier = h.TierClass, icon = h.Icon }),
        }, JsonConfig.CamelCase);

        return View(model: payload);
    }
}
