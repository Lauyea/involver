using DataAccess.Data;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Lists;

/// <summary>
/// 稍後觀看的固定入口（Issue #286）：已經使用過就轉到清單頁；還沒使用過時顯示空狀態，不在瀏覽時建立清單
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Authorize]
public class WatchLaterModel(IContentListService contentListService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 轉到稍後觀看，或顯示空狀態
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>轉址或頁面</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        var listId = await contentListService.GetWatchLaterIdAsync(userManager.GetUserId(User), cancellationToken);
        return listId is { } id ? RedirectToPage("./Details", new { id }) : Page();
    }
}
