using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的系列角色卡格式（Issue #340）：作者為系列設定固定的角色卡欄位，
/// 系列裡每條支線的角色募集都用這一份，核心讀者照格式填寫。
/// 編輯介面是 CharacterCardEditor View Component（Vue），儲存時把欄位以表單送回這一頁
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
public class SeriesCharacterCardModel(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 角色卡的欄位
    /// </summary>
    [BindProperty]
    public List<CharacterFieldInput> Fields { get; set; } = [];

    /// <summary>
    /// 頁面資料
    /// </summary>
    public CharacterCardEditor Editor { get; private set; }

    /// <summary>
    /// 送出失敗時保留的欄位，交給編輯器重新顯示；一般顯示時為 null
    /// </summary>
    public IReadOnlyList<CharacterFieldInput> PostedFields { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示目前的角色卡格式
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己的系列時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Editor = await recruitmentService.GetCardEditorAsync(UserId, Id, cancellationToken);
        if (Editor == null)
        {
            return NotFound();
        }

        return Page();
    }

    /// <summary>
    /// 儲存角色卡格式
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；失敗時重新顯示</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var result = await recruitmentService.SaveCardAsync(UserId, Id, Fields, cancellationToken);
        if (!result.Succeeded)
        {
            Editor = await recruitmentService.GetCardEditorAsync(UserId, Id, cancellationToken);
            if (Editor == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.ErrorMessage);
            PostedFields = Fields;
            return Page();
        }

        StatusMessage = "已儲存角色卡格式，系列裡的角色募集都會用這一份。";
        return RedirectToPage(new { id = Id });
    }
}
