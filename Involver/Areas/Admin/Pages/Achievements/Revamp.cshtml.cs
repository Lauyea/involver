using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Authorization.Admin;
using Involver.Models.ViewModels;
using Involver.Services;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages.Achievements;

/// <summary>
/// 補發與改版工具：試算、清除改版前的取得紀錄、全員重新評估並發幣、建立大放送通知。
/// 每個步驟都可以重複執行，不會重複發幣
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="revampService">改版工具</param>
[Authorize(Policy = AdminPolicies.Achievements)]
public class RevampModel(
    ApplicationDbContext context,
    IAchievementRevampService revampService) : AdminPageModel
{
    /// <summary>
    /// 改版的分界時間
    /// </summary>
    public DateTime? Cutoff { get; private set; }

    /// <summary>
    /// 重置會清除的取得紀錄（依成就）
    /// </summary>
    public List<AchievementResetRow> ResetRows { get; private set; } = [];

    /// <summary>
    /// 預設保留的成就：只在登入當下評估的成就清除後無法補回
    /// </summary>
    public HashSet<int> DefaultKeep { get; private set; } = [];

    /// <summary>
    /// 已經建立的大放送通知數
    /// </summary>
    public int GiveawayCount { get; private set; }

    /// <summary>
    /// 擁有成就的使用者數（會收到大放送通知的人）
    /// </summary>
    public int OwnerCount { get; private set; }

    /// <summary>
    /// 試算的進度；還沒試算時為 null
    /// </summary>
    public AchievementBatchProgress Preview { get; private set; }

    /// <summary>
    /// 全員重新評估的進度；還沒執行時為 null
    /// </summary>
    public AchievementBatchProgress Backfill { get; private set; }

    /// <summary>
    /// 載入各步驟的現況
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
    }

    /// <summary>
    /// 試算一批使用者
    /// </summary>
    /// <param name="progress">之前各批的累計</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>本頁與試算進度</returns>
    public async Task<IActionResult> OnPostPreviewAsync(AchievementBatchProgress progress, CancellationToken cancellationToken)
    {
        var batch = await revampService.RunBatchAsync(AchievementBatchMode.Preview, null, withReward: false, notify: false, progress?.NextCursor, cancellationToken);
        Preview = (progress ?? new AchievementBatchProgress()).Add(batch);
        await LoadAsync(cancellationToken);
        return Page();
    }

    /// <summary>
    /// 清除改版前的取得紀錄
    /// </summary>
    /// <param name="keep">保留取得紀錄的成就</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostResetAsync(List<int> keep, CancellationToken cancellationToken)
    {
        var deleted = await revampService.ResetAsync(keep ?? [], cancellationToken);
        StatusMessage = $"已清除 {deleted} 筆改版前的取得紀錄。";
        return RedirectToPage();
    }

    /// <summary>
    /// 全員重新評估並發幣（一批）
    /// </summary>
    /// <param name="progress">之前各批的累計</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>本頁與進度</returns>
    public async Task<IActionResult> OnPostBackfillAsync(AchievementBatchProgress progress, CancellationToken cancellationToken)
    {
        // 改版時每個人會一次解鎖很多成就，用大放送對話框告訴大家，不逐一通知
        var batch = await revampService.RunBatchAsync(AchievementBatchMode.Backfill, null, withReward: true, notify: false, progress?.NextCursor, cancellationToken);
        Backfill = (progress ?? new AchievementBatchProgress()).Add(batch);
        await LoadAsync(cancellationToken);
        return Page();
    }

    /// <summary>
    /// 建立大放送通知
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostGiveawayAsync(CancellationToken cancellationToken)
    {
        var created = await revampService.CreateGiveawayNotificationsAsync(cancellationToken);
        StatusMessage = created == 0 ? "沒有需要建立的大放送通知。" : $"已建立 {created} 則大放送通知。";
        return RedirectToPage();
    }

    /// <summary>
    /// 載入各步驟的現況
    /// </summary>
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Cutoff = await revampService.GetCutoffAsync(cancellationToken);
        var rows = await revampService.GetResetPreviewAsync(cancellationToken);
        ResetRows = rows.Select(r => r.Row).ToList();
        DefaultKeep = rows
            .Where(r => AchievementTriggers.LoginMoment.Contains(r.Metric))
            .Select(r => r.Row.AchievementId)
            .ToHashSet();
        GiveawayCount = await revampService.CountGiveawayNotificationsAsync(cancellationToken);
        OwnerCount = await context.Set<ProfileAchievement>()
            .Select(pa => pa.ProfileID)
            .Distinct()
            .CountAsync(cancellationToken);
    }
}
