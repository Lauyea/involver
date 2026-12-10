using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Novels;

/// <summary>
/// 支線的角色募集頁（Issue #340）：所有人看得到需要的角色與世界的限制；
/// 系列的核心讀者可以填角色卡投稿，也看得到自己投稿的狀態
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
[AllowAnonymous]
public class RecruitmentModel(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 支線小說 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 角色名稱
    /// </summary>
    [BindProperty]
    public string CharacterName { get; set; }

    /// <summary>
    /// 角色卡各欄位的內容，順序和欄位相同
    /// </summary>
    [BindProperty]
    public List<string> Values { get; set; } = [];

    /// <summary>
    /// 投稿人看到的角色卡版本
    /// </summary>
    [BindProperty]
    public long FieldsVersion { get; set; }

    /// <summary>
    /// 頁面資料
    /// </summary>
    public RecruitmentPublicView View { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示募集
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；沒有募集時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        View = await recruitmentService.GetPublicAsync(Id, userManager.GetUserId(User), cancellationToken);
        return View == null ? NotFound() : Page();
    }

    /// <summary>
    /// 核心讀者投稿角色
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；失敗時保留填寫的內容重新顯示</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Challenge();
        }

        var result = await recruitmentService.SubmitAsync(Id, userId, FieldsVersion, CharacterName, Values, cancellationToken);
        if (!result.Succeeded)
        {
            View = await recruitmentService.GetPublicAsync(Id, userId, cancellationToken);
            if (View == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.ErrorMessage);
            return Page();
        }

        StatusMessage = "已送出投稿，作者回覆後會通知你。";
        return RedirectToPage(new { id = Id });
    }
}
