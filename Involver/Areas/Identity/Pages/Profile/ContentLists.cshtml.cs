using DataAccess.Data;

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
    /// 公開的清單，最近更新的在前
    /// </summary>
    public List<ContentListSummary> Lists { get; private set; } = [];

    /// <summary>
    /// 瀏覽者是否為本人（顯示「管理我的清單」）
    /// </summary>
    public bool IsOwner { get; private set; }

    /// <summary>
    /// 顯示公開清單
    /// </summary>
    /// <param name="id">ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到會員時 404</returns>
    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
    {
        Profile = await context.Profiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);
        if (Profile == null)
        {
            return NotFound();
        }

        IsOwner = userManager.GetUserId(User) == id;
        Lists = await contentListService.GetPublicListsAsync(id, cancellationToken);
        return Page();
    }
}
