using DataAccess.Data;

using Involver.Common;
using Involver.Models.ViewModels.Profiles;
using Involver.Services;
using Involver.Services.Profiles;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

/// <summary>
/// 我的參與：投過的投票、自己選的選項與結果（Issue #299）。投了什麼選項可能算個人隱私，只有本人看得到
/// </summary>
[Authorize]
public class ParticipationModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService,
    IProfileParticipationService participationService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 個人檔案
    /// </summary>
    public DataAccess.Models.Profile Profile { get; set; }

    /// <summary>
    /// 頁面內容
    /// </summary>
    public ParticipationPageViewModel PageViewModel { get; set; }

    /// <summary>
    /// 顯示我的參與
    /// </summary>
    /// <param name="id">ProfileID；省略時為登入者本人</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是本人時 403</returns>
    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
    {
        var me = UserManager.GetUserId(User);
        id ??= me;
        if (id != me)
        {
            return Forbid();
        }

        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);
        if (Profile == null)
        {
            return NotFound();
        }

        PageViewModel = new ParticipationPageViewModel
        {
            Identities = await participationService.GetIdentitiesAsync(id, cancellationToken),
            Rows = await participationService.GetVotesAsync(id, 1, cancellationToken),
        };

        return Page();
    }

    /// <summary>
    /// 往下捲動時載入下一頁
    /// </summary>
    /// <param name="pageIndex">頁碼，從 1 開始</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這一頁的列；沒有更多時是空的內容</returns>
    public async Task<IActionResult> OnGetLoadMoreAsync(int pageIndex, CancellationToken cancellationToken)
    {
        var me = UserManager.GetUserId(User);
        if (me == null)
        {
            return Forbid();
        }

        var rows = await participationService.GetVotesAsync(me, pageIndex, cancellationToken);
        return Partial("_ParticipationListPartial", rows);
    }
}
