using Involver.Authorization.Admin;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages.Payouts;

/// <summary>
/// 分潤清單：每位創作者的累積未提領、可提領與已撥金額，以及離提領條件還差什麼；
/// 只有符合提領條件、沒有被封鎖的特約作家能標記撥款，標記會寫入管理者操作紀錄
/// </summary>
/// <param name="payoutService">撥款服務</param>
[Authorize(Policy = AdminPolicies.Payouts)]
public class IndexModel(IPayoutService payoutService) : AdminPageModel
{
    /// <summary>
    /// 是否只列有未提領收入的創作者
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public bool PendingOnly { get; set; } = true;

    /// <summary>
    /// 撥款狀態
    /// </summary>
    public List<CreatorPayoutSummary> Summaries { get; private set; } = [];

    /// <summary>
    /// 可撥金額合計：符合提領條件、沒有被封鎖的特約作家的可提領金額
    /// </summary>
    public decimal TotalWithdrawable { get; private set; }

    /// <summary>
    /// 累積未提領金額合計（含本月累計中、等待期與沒達條件的收入），也就是平台應付的分潤
    /// </summary>
    public decimal TotalUnpaid { get; private set; }

    /// <summary>
    /// 已撥金額合計
    /// </summary>
    public decimal TotalPaid { get; private set; }

    /// <summary>
    /// 載入撥款狀態
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var all = await payoutService.GetSummariesAsync(cancellationToken);
        TotalWithdrawable = all.Where(s => s.Withdrawal.CanWithdraw).Sum(s => s.Withdrawal.WithdrawableAmount);
        TotalUnpaid = all.Sum(s => s.Withdrawal.UnpaidAmount);
        TotalPaid = all.Sum(s => s.Withdrawal.PaidAmount);
        Summaries = PendingOnly ? all.Where(s => s.Withdrawal.UnpaidAmount > 0).ToList() : all;
    }

    /// <summary>
    /// 把創作者所有可提領的月份標記為已撥款；沒達提領條件，或可提領金額和畫面上的不同時不標記
    /// </summary>
    /// <param name="profileId">創作者 ID</param>
    /// <param name="expectedAmount">管理員在畫面上看到的可提領金額</param>
    /// <param name="note">備註（例如轉帳編號）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到列表</returns>
    public async Task<IActionResult> OnPostMarkPaidAsync(string profileId, decimal? expectedAmount, string note, CancellationToken cancellationToken)
    {
        if (expectedAmount is not { } expected)
        {
            StatusMessage = "錯誤：沒有收到畫面上的可提領金額，請重新整理後再試一次。";
            return RedirectToPage(new { PendingOnly });
        }

        PayoutMarkResult result;
        try
        {
            result = await payoutService.MarkPaidAsync(profileId, expected, note, cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 兩位管理者同時標記，或重複送出：唯一索引擋下了重複撥款
            StatusMessage = "錯誤：這些月份剛剛已被標記為已撥款，請重新整理確認。";
            return RedirectToPage(new { PendingOnly });
        }

        StatusMessage = result.Months == 0
            ? $"錯誤：{result.Rejection ?? "這位創作者沒有可提領的月份。"}"
            : $"已標記 {result.Months} 個月、共 {result.Amount:N0} 元為已撥款。";

        return RedirectToPage(new { PendingOnly });
    }
}
