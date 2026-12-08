using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Models.ViewModels;
using Involver.Models.ViewModels.Profiles;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

/// <summary>
/// 個人成就頁：只列出已解鎖的成就，未解鎖的成就、總數與進度都不顯示，保留探索的樂趣。
/// 本人看時，上方另外顯示每週任務
/// </summary>
[AllowAnonymous]
public class AchievementsModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService,
    IAchievementProfileService achievementProfileService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 成就頁的主人
    /// </summary>
    public DataAccess.Models.Profile Profile { get; set; }

    /// <summary>
    /// 已解鎖的成就與統計
    /// </summary>
    public ProfileAchievementsViewModel Achievements { get; set; }

    /// <summary>
    /// 目前登入的人是否為成就頁的主人
    /// </summary>
    public bool ProfileOwner { get; set; }

    /// <summary>
    /// 本人的每週任務（Issue #300 從「我的書房」移過來）；別人看成就頁時是 null，不顯示
    /// </summary>
    public WeeklyMissionsViewModel WeeklyMissions { get; set; }

    /// <summary>
    /// 顯示個人成就頁
    /// </summary>
    /// <param name="id">使用者 ID；沒有時顯示目前登入者的成就頁</param>
    /// <param name="category">只看這個分類（列舉名稱）</param>
    /// <param name="sort">排序（列舉名稱），預設為最近解鎖</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnGetAsync(string id, string category, string sort, CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        if (string.IsNullOrEmpty(id))
        {
            // 通知與對話框的「查看成就」連到這裡，不必知道使用者 ID
            return userId is null
                ? Challenge()
                : RedirectToPage(new { id = userId, category, sort });
        }

        Profile = await Context.Profiles
            .Where(p => p.ProfileID == id)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (Profile is null)
        {
            return NotFound();
        }

        ProfileOwner = userId == id;
        if (ProfileOwner)
        {
            var missions = await Context.Missions
                .Where(m => m.ProfileID == id)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            WeeklyMissions = WeeklyMissionsViewModel.From(missions);
        }

        Achievements = await achievementProfileService.GetUnlockedAsync(
            id,
            ParseDefined<AchievementCategory>(category),
            ParseDefined<AchievementSort>(sort) ?? AchievementSort.Recent,
            cancellationToken);

        return Page();
    }

    /// <summary>
    /// 解析查詢字串的列舉名稱；不是定義的名稱（包含數字、用逗號串起來的多個名稱）時回傳 null
    /// </summary>
    private static TEnum? ParseDefined<TEnum>(string value) where TEnum : struct, Enum =>
        !string.IsNullOrEmpty(value)
            && !value.Contains(',')
            && Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed)
            && !int.TryParse(value, out _)
            ? parsed
            : null;
}
