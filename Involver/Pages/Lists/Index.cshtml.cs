using DataAccess.Data;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Lists;

/// <summary>
/// 我的清單（Issue #286）：稍後觀看、喜歡的內容與自訂清單
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Authorize]
public class IndexModel(IContentListService contentListService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 稍後觀看、喜歡的內容的數量與自訂清單
    /// </summary>
    public MyListsOverview Overview { get; private set; }

    /// <summary>
    /// 載入我的清單
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Overview = await contentListService.GetOverviewAsync(userManager.GetUserId(User), cancellationToken);
    }
}
