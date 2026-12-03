using DataAccess.Data;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Lists;

/// <summary>
/// 我的清單（Issue #286）：稍後觀看、喜歡的內容、自訂清單與最近刪除（還能復原）的清單
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Authorize]
public class IndexModel(IContentListService contentListService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 剛刪除的清單 ID（清單頁刪除後導向 <c>/Lists?deleted={id}</c>），用來在頁面上方顯示「復原」
    /// </summary>
    [BindProperty(SupportsGet = true, Name = "deleted")]
    public int? DeletedId { get; set; }

    /// <summary>
    /// 稍後觀看、喜歡的內容的數量、自訂清單與最近刪除的清單
    /// </summary>
    public MyListsOverview Overview { get; private set; }

    /// <summary>
    /// 剛刪除、還能復原的清單；沒有時為 null
    /// </summary>
    public DeletedContentListSummary JustDeleted { get; private set; }

    /// <summary>
    /// 載入我的清單
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Overview = await contentListService.GetOverviewAsync(userManager.GetUserId(User), cancellationToken);
        JustDeleted = DeletedId is { } id
            ? Overview.RecentlyDeleted.FirstOrDefault(l => l.Id == id)
            : null;
    }

    /// <summary>
    /// 距離復原期限還有幾天（不足一天算一天）
    /// </summary>
    /// <param name="list">已刪除的清單</param>
    /// <returns>天數，至少 1</returns>
    public static int DaysLeft(DeletedContentListSummary list) =>
        Math.Max(1, (int)Math.Ceiling((list.RestoreDeadline - DateTime.Now).TotalDays));
}
