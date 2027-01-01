using System.ComponentModel.DataAnnotations;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心「系列」（Issue #241）：列出自己的系列、新增系列
/// </summary>
/// <param name="seriesService">系列服務</param>
/// <param name="userManager">帳號管理</param>
/// <param name="achievementService">成就服務</param>
public class SeriesModel(
    ISeriesService seriesService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 自己的系列
    /// </summary>
    public List<SeriesSummary> Series { get; private set; } = [];

    /// <summary>
    /// 新系列的名稱
    /// </summary>
    [BindProperty]
    [Display(Name = "系列名稱")]
    [StringLength(Parameters.ArticleTitleLength)]
    public string NewTitle { get; set; }

    /// <summary>
    /// 新系列的說明
    /// </summary>
    [BindProperty]
    [Display(Name = "說明")]
    [StringLength(Parameters.SeriesDescriptionLength)]
    public string NewDescription
    {
        get;
        // 輸入框的字數上限把換行算成一個字，表單送出的是 CRLF；先統一成 LF，檢查的字數才會和畫面一致
        set => field = value?.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 列出系列
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Series = await seriesService.GetAuthorSeriesAsync(UserId, cancellationToken: cancellationToken);
        return Page();
    }

    /// <summary>
    /// 新增系列，成功後前往系列編輯頁加入作品
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列編輯頁；失敗時重新顯示</returns>
    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        var result = await seriesService.CreateAsync(UserId, NewTitle, NewDescription, cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(nameof(NewTitle), result.ErrorMessage);
            Series = await seriesService.GetAuthorSeriesAsync(UserId, cancellationToken: cancellationToken);
            return Page();
        }

        var toasts = await achievementService.EvaluateAsync(UserId, [AchievementMetric.SeriesCreated], cancellationToken);
        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        StatusMessage = "已新增系列，接著把作品加入系列。";
        return RedirectToPage("./SeriesEdit", new { id = result.SeriesId });
    }
}
