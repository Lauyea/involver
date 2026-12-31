using DataAccess.Data;

using Involver.Common;
using Involver.Models.ViewModels.Lists;
using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

/// <summary>
/// 個人檔案的「清單」分頁（Issue #286）：這個會員的公開清單。私人清單與稍後觀看不列出，本人也一樣
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[AllowAnonymous]
public class ContentListsModel(
    ApplicationDbContext context,
    IContentListService contentListService,
    UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 個人檔案
    /// </summary>
    public DataAccess.Models.Profile Profile { get; private set; }

    /// <summary>
    /// 這一頁公開的清單，最近更新的在前
    /// </summary>
    public PaginatedList<ContentListSummary> Lists { get; private set; }

    /// <summary>
    /// 分頁；只有一頁時不顯示
    /// </summary>
    public PaginationViewModel Pagination { get; private set; }

    /// <summary>
    /// 瀏覽者是否為本人（顯示「管理我的清單」）
    /// </summary>
    public bool IsOwner { get; private set; }

    /// <summary>
    /// 顯示公開清單
    /// </summary>
    /// <param name="id">ProfileID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）；沒有指定時是第一頁</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到會員時 404</returns>
    public async Task<IActionResult> OnGetAsync(string id, int? pageIndex, CancellationToken cancellationToken)
    {
        Profile = await context.Profiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);
        if (Profile == null)
        {
            return NotFound();
        }

        IsOwner = userManager.GetUserId(User) == id;
        Lists = await contentListService.GetPublicListsAsync(id, pageIndex ?? 1, cancellationToken);
        Pagination = new PaginationViewModel
        {
            PageIndex = Lists.PageIndex,
            TotalPages = Lists.TotalPages,
            PageName = "/Profile/ContentLists",
            Label = "清單分頁",
            RouteValues = new Dictionary<string, string> { ["id"] = id },
        };
        return Page();
    }
}
