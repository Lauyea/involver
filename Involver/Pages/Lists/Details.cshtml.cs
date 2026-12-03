using DataAccess.Data;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Lists;

/// <summary>
/// 清單頁（Issue #286）：名稱、說明、擁有者與依順序列出的作品。
/// 私人清單只有擁有者看得到，其他人（包含直接輸入網址）一律 404
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[AllowAnonymous]
public class DetailsModel(IContentListService contentListService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 清單頁資料
    /// </summary>
    public ContentListPage List { get; private set; }

    /// <summary>
    /// 顯示清單
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到或沒有權限時 404</returns>
    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        List = await contentListService.GetListPageAsync(id, userManager.GetUserId(User), cancellationToken);
        return List == null ? NotFound() : Page();
    }
}
