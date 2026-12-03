using System.Text;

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
/// 成就列表：條件、獎勵、擁有人數與狀態；可篩選、搜尋，並匯出 JSON
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="catalogService">成就管理</param>
[Authorize(Policy = AdminPolicies.Achievements)]
public class IndexModel(
    ApplicationDbContext context,
    IAchievementCatalogService catalogService) : AdminPageModel
{
    /// <summary>
    /// 只看這個分類
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public AchievementCategory? Category { get; set; }

    /// <summary>
    /// 發放狀態
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public AchievementStatusFilter Status { get; set; }

    /// <summary>
    /// 搜尋名稱、代碼或說明
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Search { get; set; }

    /// <summary>
    /// 成就
    /// </summary>
    public List<AchievementAdminRow> Rows { get; private set; } = [];

    /// <summary>
    /// 使用者數（擁有比例的分母）
    /// </summary>
    public int UserCount { get; private set; }

    /// <summary>
    /// 全部成就數（不受篩選影響）
    /// </summary>
    public int TotalCount { get; private set; }

    /// <summary>
    /// 發放中的成就數
    /// </summary>
    public int ActiveCount { get; private set; }

    /// <summary>
    /// 載入成就列表
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Rows = await catalogService.GetListAsync(Category, Status, Search, cancellationToken);
        UserCount = await context.Profiles.CountAsync(cancellationToken);
        TotalCount = await context.Achievements.CountAsync(cancellationToken);
        ActiveCount = await context.Achievements.CountAsync(a => a.IsActive, cancellationToken);
    }

    /// <summary>
    /// 匯出全部成就為 JSON
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>JSON 檔</returns>
    public async Task<IActionResult> OnGetExportAsync(CancellationToken cancellationToken)
    {
        var json = await catalogService.ExportAsync(cancellationToken);
        return File(Encoding.UTF8.GetBytes(json), "application/json", $"achievements-{DateTime.Now:yyyyMMdd}.json");
    }

    /// <summary>
    /// 擁有比例
    /// </summary>
    /// <param name="owners">擁有人數</param>
    /// <returns>例如「12%」</returns>
    public string OwnerPercent(int owners) => FormatOwnerPercent(owners, UserCount);

    /// <summary>
    /// 擁有比例的顯示文字；沒有人擁有時顯示 0%，不顯示「&lt; 0.1%」
    /// </summary>
    /// <param name="owners">擁有的人數</param>
    /// <param name="users">使用者總數</param>
    /// <returns>例如「0%」「&lt; 0.1%」「12%」</returns>
    public static string FormatOwnerPercent(int owners, int users) =>
        owners == 0 ? "0%" : UnlockedAchievementItem.FormatRarity(owners * 100.0 / Math.Max(users, 1));
}
