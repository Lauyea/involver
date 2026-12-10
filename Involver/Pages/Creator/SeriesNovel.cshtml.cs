using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的作品定位（Issue #340）：設定系列裡的小說是主線、正典支線還是 IF／番外，
/// 支線再設定狀態與掛到主線的章節。只能設定自己系列裡的小說；其他一律回 404
/// </summary>
/// <param name="sideStoryService">主線與支線服務</param>
/// <param name="userManager">帳號管理</param>
public class SeriesNovelModel(ISideStoryService sideStoryService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 小說 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int NovelId { get; set; }

    /// <summary>
    /// 表單的值
    /// </summary>
    [BindProperty]
    public SeriesPlacementInput Input { get; set; } = new();

    /// <summary>
    /// 小說、系列與可以掛載的主線章節
    /// </summary>
    public SeriesPlacementForm Form { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示目前的定位
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己系列裡的小說時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Form = await sideStoryService.GetPlacementFormAsync(UserId, Id, NovelId, cancellationToken);
        if (Form == null)
        {
            return NotFound();
        }

        Input = Form.Current;
        return Page();
    }

    /// <summary>
    /// 儲存定位
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到系列編輯頁；失敗時重新顯示</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        // 定位或狀態不是有效的值時，不要當成預設的主線存檔
        var result = ModelState.IsValid
            ? await sideStoryService.UpdatePlacementAsync(UserId, Id, NovelId, Input, cancellationToken)
            : new SeriesPlacementResult("請選擇定位與狀態");
        if (!result.Succeeded)
        {
            Form = await sideStoryService.GetPlacementFormAsync(UserId, Id, NovelId, cancellationToken);
            if (Form == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.ErrorMessage);
            return Page();
        }

        StatusMessage = "已儲存作品定位。";
        return RedirectToPage("./SeriesEdit", new { id = Id });
    }
}
