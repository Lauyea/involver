using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的「引用支線結果」（Issue #340 影響回流）：主線章節標記引用了哪場投票或哪條正典支線，
/// 標記後通知當初參與的讀者
/// </summary>
/// <param name="citationService">引用服務</param>
/// <param name="userManager">帳號管理</param>
public class CitationsModel(IResultCitationService citationService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 主線章節 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int EpisodeId { get; set; }

    /// <summary>
    /// 要引用的結果：投票為 v:ID，整條支線為 n:ID
    /// </summary>
    [BindProperty]
    public string Target { get; set; }

    /// <summary>
    /// 頁面資料
    /// </summary>
    public CitationEditor Editor { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示已引用與可以引用的結果
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己已發布的主線章節時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Editor = await citationService.GetEditorAsync(UserId, EpisodeId, cancellationToken);
        return Editor == null ? NotFound() : Page();
    }

    /// <summary>
    /// 標記引用一個結果
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostAddAsync(CancellationToken cancellationToken)
    {
        var result = await citationService.AddAsync(UserId, EpisodeId, Target, cancellationToken);
        StatusMessage = !result.Succeeded
            ? $"錯誤：{result.ErrorMessage}"
            : result.NotifiedCount > 0
                ? $"已標記引用，並通知了 {result.NotifiedCount} 位參與過的讀者。"
                : "已標記引用。這個結果目前沒有可以通知的讀者。";
        return RedirectToPage(new { episodeId = EpisodeId });
    }

    /// <summary>
    /// 取消一筆引用
    /// </summary>
    /// <param name="citationId">引用紀錄 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostRemoveAsync(int citationId, CancellationToken cancellationToken)
    {
        var result = await citationService.RemoveAsync(UserId, citationId, cancellationToken);
        StatusMessage = result.Succeeded ? "已取消引用。已經送出的通知不會收回。" : $"錯誤：{result.ErrorMessage}";
        return RedirectToPage(new { episodeId = EpisodeId });
    }
}
