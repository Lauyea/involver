using System.ComponentModel.DataAnnotations;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.Recommendation;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的系列編輯（Issue #241）：改名稱與說明、加入既有作品、移出作品、刪除系列。
/// 只能管理自己的系列；別人的系列一律回 404
/// </summary>
/// <param name="seriesService">系列服務</param>
/// <param name="userManager">帳號管理</param>
public class SeriesEditModel(ISeriesService seriesService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 系列與其中的作品（包含被封鎖的作品）
    /// </summary>
    public SeriesPageData Series { get; private set; }

    /// <summary>
    /// 還沒有系列的作品
    /// </summary>
    public List<WorkLink> UnassignedWorks { get; private set; } = [];

    /// <summary>
    /// 系列名稱
    /// </summary>
    [BindProperty]
    [Display(Name = "系列名稱")]
    [StringLength(Parameters.ArticleTitleLength)]
    public string Title { get; set; }

    /// <summary>
    /// 系列說明
    /// </summary>
    [BindProperty]
    [Display(Name = "說明")]
    [StringLength(Parameters.SeriesDescriptionLength)]
    public string Description
    {
        get;
        // 輸入框的字數上限把換行算成一個字，表單送出的是 CRLF；先統一成 LF，檢查的字數才會和畫面一致
        set => field = value?.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// 要加入的小說
    /// </summary>
    [BindProperty]
    public List<int> NovelIds { get; set; } = [];

    /// <summary>
    /// 要加入的文章
    /// </summary>
    [BindProperty]
    public List<int> ArticleIds { get; set; } = [];

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示系列
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己的系列時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (!await LoadAsync(cancellationToken))
        {
            return NotFound();
        }

        Title = Series.Title;
        Description = Series.Description;
        return Page();
    }

    /// <summary>
    /// 修改名稱與說明
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>重新導向；失敗時重新顯示</returns>
    public async Task<IActionResult> OnPostUpdateAsync(CancellationToken cancellationToken)
    {
        var result = await seriesService.UpdateAsync(UserId, Id, Title, Description, cancellationToken);
        if (!result.Succeeded)
        {
            if (!await LoadAsync(cancellationToken))
            {
                return NotFound();
            }

            ModelState.AddModelError(nameof(Title), result.ErrorMessage);
            return Page();
        }

        StatusMessage = "已儲存系列。";
        return RedirectToPage(new { id = Id });
    }

    /// <summary>
    /// 加入勾選的既有作品
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>重新導向</returns>
    public async Task<IActionResult> OnPostAddAsync(CancellationToken cancellationToken)
    {
        var result = await seriesService.AddWorksAsync(UserId, Id, NovelIds, ArticleIds, cancellationToken);
        StatusMessage = result.Succeeded ? "已加入作品。" : $"Error：{result.ErrorMessage}";
        return RedirectToPage(new { id = Id });
    }

    /// <summary>
    /// 把作品移出系列
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>重新導向</returns>
    public async Task<IActionResult> OnPostRemoveAsync(RecommendationContentType type, int workId, CancellationToken cancellationToken)
    {
        var result = await seriesService.RemoveWorkAsync(UserId, Id, type, workId, cancellationToken);
        StatusMessage = result.Succeeded ? "已移出作品，作品本身沒有刪除。" : $"Error：{result.ErrorMessage}";
        return RedirectToPage(new { id = Id });
    }

    /// <summary>
    /// 刪除系列：作品保留，續作關係不受影響
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到系列列表</returns>
    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken cancellationToken)
    {
        var result = await seriesService.DeleteAsync(UserId, Id, cancellationToken);
        if (!result.Succeeded)
        {
            return NotFound();
        }

        StatusMessage = "已刪除系列，其中的作品都還在。";
        return RedirectToPage("./Series");
    }

    /// <summary>
    /// 讀取系列；只能看自己的系列
    /// </summary>
    /// <returns>是否找到自己的系列</returns>
    private async Task<bool> LoadAsync(CancellationToken cancellationToken)
    {
        Series = await seriesService.GetSeriesPageAsync(Id, includeBlocked: true, cancellationToken);
        if (Series == null || Series.AuthorId != UserId)
        {
            return false;
        }

        UnassignedWorks = await seriesService.GetUnassignedWorksAsync(UserId, cancellationToken);
        return true;
    }
}
