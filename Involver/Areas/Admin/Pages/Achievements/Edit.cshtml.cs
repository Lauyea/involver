using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Authorization.Admin;
using Involver.Models.ViewModels;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages.Achievements;

/// <summary>
/// 新增或修改成就。代碼建立後不能修改；條件選「管理員頒發」時不使用門檻
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="catalogService">成就管理</param>
[Authorize(Policy = AdminPolicies.Achievements)]
public class EditModel(
    ApplicationDbContext context,
    IAchievementCatalogService catalogService) : AdminPageModel
{
    /// <summary>
    /// 修改的成就 ID；新增時為 null
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int? Id { get; set; }

    /// <summary>
    /// 表單內容
    /// </summary>
    [BindProperty]
    public AchievementDefinition Input { get; set; } = new();

    /// <summary>
    /// 驗證錯誤
    /// </summary>
    public IReadOnlyList<string> Errors { get; private set; } = [];

    /// <summary>
    /// 是否為新增
    /// </summary>
    public bool IsNew => Id is null;

    /// <summary>
    /// 載入要修改的成就
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到成就時為 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (IsNew)
        {
            return Page();
        }

        var achievement = await context.Achievements
            .Where(a => a.AchievementID == Id)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (achievement is null)
        {
            return NotFound();
        }

        Input = AchievementDefinition.From(achievement);
        return Page();
    }

    /// <summary>
    /// 儲存
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時到詳細頁；失敗時留在表單並顯示錯誤</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (IsNew)
        {
            var (achievement, errors) = await catalogService.CreateAsync(Input, cancellationToken);
            if (achievement is null)
            {
                Errors = errors;
                return Page();
            }

            StatusMessage = achievement.Metric == AchievementMetric.Manual
                ? $"已新增成就「{achievement.Title}」。"
                : $"已新增成就「{achievement.Title}」。已經符合條件的人要等下次觸發才會解鎖，需要時可以在下方補發。";
            return RedirectToPage("./Details", new { id = achievement.AchievementID });
        }

        var before = await context.Achievements
            .Where(a => a.AchievementID == Id)
            .Select(a => new { a.Metric, a.Threshold })
            .FirstOrDefaultAsync(cancellationToken);
        if (before is null)
        {
            return NotFound();
        }

        var updateErrors = await catalogService.UpdateAsync(Id.Value, Input, cancellationToken);
        if (updateErrors.Count > 0)
        {
            Errors = updateErrors;
            return Page();
        }

        var conditionChanged = Input.Metric != before.Metric.ToString() || Input.Threshold != before.Threshold;
        StatusMessage = conditionChanged && Input.Metric != nameof(AchievementMetric.Manual)
            ? "已儲存。條件改變後，已經符合條件的人要等下次觸發才會解鎖，需要時可以在下方補發。"
            : "已儲存。";
        return RedirectToPage("./Details", new { id = Id });
    }
}
