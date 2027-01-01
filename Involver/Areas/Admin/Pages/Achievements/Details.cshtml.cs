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
/// 成就詳細：取得者清單、手動頒發與撤回、補發給已符合條件的人、停發與刪除
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="catalogService">成就管理</param>
/// <param name="revampService">補發</param>
[Authorize(Policy = AdminPolicies.Achievements)]
public class DetailsModel(
    ApplicationDbContext context,
    IAchievementCatalogService catalogService,
    IAchievementRevampService revampService) : AdminPageModel
{
    /// <summary>
    /// 每頁顯示的取得者數
    /// </summary>
    public const int PageSize = 50;

    /// <summary>
    /// 成就 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 取得者清單的頁碼
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int PageIndex { get; set; } = 1;

    /// <summary>
    /// 成就
    /// </summary>
    public Achievement Achievement { get; private set; }

    /// <summary>
    /// 擁有人數
    /// </summary>
    public int OwnerCount { get; private set; }

    /// <summary>
    /// 使用者數
    /// </summary>
    public int UserCount { get; private set; }

    /// <summary>
    /// 這一頁的取得者（最近取得的在前）
    /// </summary>
    public List<AchievementOwnerRow> Owners { get; private set; } = [];

    /// <summary>
    /// 取得者清單的總頁數
    /// </summary>
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(OwnerCount / (double)PageSize));

    /// <summary>
    /// 補發的進度；還沒補發時為 null
    /// </summary>
    public AchievementBatchProgress Backfill { get; private set; }

    /// <summary>
    /// 補發時是否發放虛擬 In 幣
    /// </summary>
    public bool BackfillWithReward { get; private set; } = true;

    /// <summary>
    /// 補發時是否通知使用者
    /// </summary>
    public bool BackfillNotify { get; private set; } = true;

    /// <summary>
    /// 這個成就可以補發（不是管理員頒發、也不是只在登入當下評估的指標）
    /// </summary>
    public bool CanBackfill => Achievement is not null && Achievement.IsActive && Services.AchievementTriggers.Backfill.Contains(Achievement.Metric);

    /// <summary>
    /// 載入成就與取得者
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到成就時為 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        return await LoadAsync(cancellationToken) ? Page() : NotFound();
    }

    /// <summary>
    /// 手動頒發
    /// </summary>
    /// <param name="user">使用者 ID 或用戶名</param>
    /// <param name="withReward">是否發放虛擬 In 幣</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostGrantAsync(string user, bool withReward, CancellationToken cancellationToken)
    {
        var error = await catalogService.GrantAsync(Id, user, withReward, cancellationToken);
        StatusMessage = error is null ? $"已頒發給「{user.Trim()}」並通知。" : $"錯誤：{error}";
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 撤回
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostRevokeAsync(string profileId, CancellationToken cancellationToken)
    {
        StatusMessage = await catalogService.RevokeAsync(Id, profileId, cancellationToken)
            ? "已撤回，之後不會再自動解鎖。已發放的虛擬 In 幣不收回。"
            : "錯誤：這位使用者沒有這個成就";
        return RedirectToPage(new { Id, PageIndex });
    }

    /// <summary>
    /// 停發或恢復發放
    /// </summary>
    /// <param name="isActive">是否發放</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostSetActiveAsync(bool isActive, CancellationToken cancellationToken)
    {
        if (!await catalogService.SetActiveAsync(Id, isActive, cancellationToken))
        {
            return NotFound();
        }

        StatusMessage = isActive ? "已恢復發放。" : "已停發。已經取得的人保留這個成就。";
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 刪除（沒有人擁有時）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時回到列表</returns>
    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken cancellationToken)
    {
        var error = await catalogService.DeleteAsync(Id, cancellationToken);
        if (error is not null)
        {
            StatusMessage = $"錯誤：{error}";
            return RedirectToPage(new { Id });
        }

        StatusMessage = "已刪除成就。";
        return RedirectToPage("./Index");
    }

    /// <summary>
    /// 補發一批使用者，頁面會自動接著送出下一批
    /// </summary>
    /// <param name="withReward">是否發放虛擬 In 幣</param>
    /// <param name="notify">是否通知使用者</param>
    /// <param name="progress">之前各批的累計</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>本頁與目前的進度</returns>
    public async Task<IActionResult> OnPostBackfillAsync(bool withReward, bool notify, AchievementBatchProgress progress, CancellationToken cancellationToken)
    {
        if (!await LoadAsync(cancellationToken))
        {
            return NotFound();
        }

        if (!CanBackfill)
        {
            StatusMessage = "錯誤：這個成就不能補發";
            return RedirectToPage(new { Id });
        }

        var batch = await revampService.RunBatchAsync(AchievementBatchMode.Backfill, Id, withReward, notify, progress?.NextCursor, cancellationToken);
        Backfill = (progress ?? new AchievementBatchProgress()).Add(batch);
        BackfillWithReward = withReward;
        BackfillNotify = notify;

        // 補發後擁有人數會變，重新載入
        await LoadAsync(cancellationToken);
        return Page();
    }

    /// <summary>
    /// 載入成就、擁有人數與這一頁的取得者
    /// </summary>
    /// <returns>找不到成就時為 false</returns>
    private async Task<bool> LoadAsync(CancellationToken cancellationToken)
    {
        Achievement = await context.Achievements
            .Where(a => a.AchievementID == Id)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (Achievement is null)
        {
            return false;
        }

        var owners = context.Set<ProfileAchievement>().Where(pa => pa.AchievementID == Id);
        OwnerCount = await owners.CountAsync(cancellationToken);
        UserCount = await context.Profiles.CountAsync(cancellationToken);
        PageIndex = Math.Clamp(PageIndex, 1, TotalPages);
        Owners = await owners
            .OrderByDescending(pa => pa.AchieveDate)
            .ThenBy(pa => pa.ProfileID)
            .Skip((PageIndex - 1) * PageSize)
            .Take(PageSize)
            .Select(pa => new AchievementOwnerRow(pa.ProfileID!, pa.Profile!.UserName, pa.AchieveDate, pa.RewardedCoins))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return true;
    }
}
