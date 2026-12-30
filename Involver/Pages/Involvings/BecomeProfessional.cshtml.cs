using System.Text.Json;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;

using Involver.Common;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Involvings;

/// <summary>
/// 申請成為特約作家：符合提領條件（累積付款人數與可提領金額，Issue #397）就可以申請，只有特約作家能提領
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="authorizationService">授權服務</param>
/// <param name="userManager">帳號管理</param>
/// <param name="achievementService">成就服務</param>
/// <param name="withdrawalService">收入累積與提領條件</param>
public class BecomeProfessionalModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService,
    ICreatorWithdrawalService withdrawalService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 申請的創作者
    /// </summary>
    public Profile Profile { get; set; }

    /// <summary>
    /// 申請的創作者 ProfileID
    /// </summary>
    public string ProfileID { get; set; }

    /// <summary>
    /// 累積付款人數、可提領金額與離條件還差多少
    /// </summary>
    public CreatorWithdrawalStatus Withdrawal { get; set; }

    /// <summary>
    /// 是否可以申請：符合提領條件，而且帳號沒有被封鎖
    /// </summary>
    public bool CanBeProfessional => Withdrawal is { MeetsConditions: true, IsBanned: false };

    /// <summary>
    /// 載入創作者與提領條件
    /// </summary>
    /// <param name="id">ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task LoadAsync(string id, CancellationToken cancellationToken)
    {
        Profile = await Context.Profiles
            .Where(p => p.ProfileID == id)
            .FirstOrDefaultAsync(cancellationToken);
        if (Profile != null)
        {
            Withdrawal = await withdrawalService.GetStatusAsync(id, cancellationToken);
        }
    }

    /// <summary>
    /// 顯示申請條件與進度
    /// </summary>
    /// <param name="id">ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
    {
        // 頁面會顯示累積收入與付款人數，只有本人看得到
        if (UserManager.GetUserId(User) is not { } userId)
        {
            return Challenge();
        }

        if (id != userId)
        {
            return Forbid();
        }

        ProfileID = id;
        await LoadAsync(id, cancellationToken);

        if (Profile != null)
        {
            return Page();
        }
        else
        {
            return NotFound();
        }
    }

    /// <summary>
    /// 成為專業作家
    /// </summary>
    /// <param name="id">ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAsync(string id, CancellationToken cancellationToken)
    {
        // 只能為自己申請成為特約作家
        if (id == null || id != UserManager.GetUserId(User))
        {
            return Forbid();
        }

        ProfileID = id;
        await LoadAsync(id, cancellationToken);
        if (CanBeProfessional)
        {
            Profile.Professional = true;

            // 明確存檔；成就服務在成就已取得時不會呼叫 SaveChanges
            await Context.SaveChangesAsync(cancellationToken);

            List<Toast> toasts = await AchievementService.EvaluateAsync(ProfileID, [AchievementMetric.Professional], cancellationToken);

            if (toasts.Count > 0)
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }
        }

        return RedirectToPage("/Profile/Index", "OnGet", new { area = "Identity", id = ProfileID });
    }
}