using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Areas.Identity.Pages.Profile;

/// <summary>
/// 舊的每週任務頁。每週任務已移到成就頁上方（Issue #300），這裡只保留永久轉址，讓書籤與外部連結還能用
/// </summary>
[AllowAnonymous]
public class MissionsModel : PageModel
{
    /// <summary>
    /// 永久轉址到成就頁的每週任務區塊；成就頁會處理沒有 id（轉到自己的頁面或要求登入）與找不到使用者的情況
    /// </summary>
    /// <param name="id">使用者 ID</param>
    /// <returns>301 轉址到成就頁的 #missions</returns>
    public IActionResult OnGet(string id) =>
        RedirectToPagePermanent("./Achievements", pageHandler: null, routeValues: new { id }, fragment: "missions");
}
