using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Novels;

/// <summary>
/// 作品的邀請連結（Issue #396）：登入後看到作品名稱與成員須知，按下加入才會成為成員。連結失效時回 404
/// </summary>
/// <param name="memberService">作品成員服務</param>
/// <param name="userManager">帳號管理</param>
public class JoinModel(INovelMemberService memberService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 邀請代碼
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; }

    /// <summary>
    /// 邀請的作品
    /// </summary>
    public NovelInvitation Invitation { get; private set; }

    /// <summary>
    /// 顯示邀請
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；連結失效時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Invitation = await memberService.GetInvitationAsync(Token, userManager.GetUserId(User), cancellationToken);
        return Invitation == null ? NotFound() : Page();
    }

    /// <summary>
    /// 加入作品
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>到作品頁；成員已滿時回到這一頁說明，連結失效時 404</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var result = await memberService.JoinAsync(Token, userManager.GetUserId(User), cancellationToken);
        if (result.NovelId is not { } novelId)
        {
            return NotFound();
        }

        return result.IsFull ? RedirectToPage(new { token = Token }) : RedirectToPage("./Details", new { id = novelId });
    }
}
