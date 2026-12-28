using DataAccess.Common;

namespace Involver.Services;

/// <summary>
/// 一個已月結、還沒撥款的創作者收入月份
/// </summary>
/// <param name="Month">月份（台灣時間，該月 1 日）</param>
/// <param name="Amount">該月的分潤收入</param>
/// <param name="WithdrawableAtUtc">可以提領的時間（UTC）：該月最後一天入帳的收入也滿 <see cref="Parameters.PayoutHoldDays"/> 天</param>
/// <param name="IsWithdrawable">現在是否已經可以提領</param>
public sealed record UnpaidIncomeMonth(DateOnly Month, decimal Amount, DateTime WithdrawableAtUtc, bool IsWithdrawable)
{
    /// <summary>
    /// 可以提領的日期（台灣時間），給畫面顯示
    /// </summary>
    public DateOnly WithdrawableOn => Month.AddMonths(1).AddDays(Parameters.PayoutHoldDays);
}

/// <summary>
/// 一位創作者的收入累積與提領條件（Issue #397）。
/// 分潤收入持續累積，不會因為月結或沒達標而消失；三項提領條件都符合、是特約作家、而且帳號沒有被封鎖，才能撥款。
/// </summary>
public sealed class CreatorWithdrawalStatus
{
    /// <summary>
    /// 創作者 ProfileID
    /// </summary>
    public required string ProfileId { get; init; }

    /// <summary>
    /// 是否為特約作家
    /// </summary>
    public bool IsProfessional { get; init; }

    /// <summary>
    /// 帳號是否被封鎖。封鎖期間收入照樣保留，解除封鎖後才能撥款
    /// </summary>
    public bool IsBanned { get; init; }

    /// <summary>
    /// 累積以實體 In 幣 Involve 或投票的不同付款人數（不含創作者自己）
    /// </summary>
    public int PayerCount { get; init; }

    /// <summary>
    /// 已月結、還沒撥款的月份，由舊到新
    /// </summary>
    public IReadOnlyList<UnpaidIncomeMonth> UnpaidMonths { get; init; } = [];

    /// <summary>
    /// 本月累計中、尚未月結的收入（<c>Profiles.MonthlyCoins</c>）
    /// </summary>
    public decimal CurrentMonthIncome { get; init; }

    /// <summary>
    /// 已撥金額
    /// </summary>
    public decimal PaidAmount { get; init; }

    /// <summary>
    /// 最後一次撥款時間（UTC）
    /// </summary>
    public DateTime? LastPaidAt { get; init; }

    /// <summary>
    /// 可以提領的月份（入帳已滿 <see cref="Parameters.PayoutHoldDays"/> 天）
    /// </summary>
    public IEnumerable<UnpaidIncomeMonth> WithdrawableMonths => UnpaidMonths.Where(m => m.IsWithdrawable);

    /// <summary>
    /// 可提領金額：已月結、入帳滿 <see cref="Parameters.PayoutHoldDays"/> 天、還沒撥款的收入
    /// </summary>
    public decimal WithdrawableAmount => WithdrawableMonths.Sum(m => m.Amount);

    /// <summary>
    /// 累積未提領金額：已月結還沒撥款的收入，加上本月累計中的收入
    /// </summary>
    public decimal UnpaidAmount => UnpaidMonths.Sum(m => m.Amount) + CurrentMonthIncome;

    /// <summary>
    /// 還在等待期的金額：本月累計中，以及入帳未滿 <see cref="Parameters.PayoutHoldDays"/> 天的月份
    /// </summary>
    public decimal HoldingAmount => UnpaidAmount - WithdrawableAmount;

    /// <summary>
    /// 下一個已月結的月份可以提領的日期（台灣時間）；沒有等待中的已月結月份時為 null
    /// </summary>
    public DateOnly? NextWithdrawableOn => UnpaidMonths
        .Where(m => !m.IsWithdrawable)
        .Select(m => (DateOnly?)m.WithdrawableOn)
        .Min();

    /// <summary>
    /// 離付款人門檻還差幾位
    /// </summary>
    public int PayersShort => Math.Max(0, Parameters.PayoutMinPayers - PayerCount);

    /// <summary>
    /// 離可提領金額門檻還差多少 In
    /// </summary>
    public decimal AmountShort => Math.Max(0, Parameters.PayoutMinAmount - WithdrawableAmount);

    /// <summary>
    /// 是否符合提領條件（付款人數與可提領金額）
    /// </summary>
    public bool MeetsConditions => PayersShort == 0 && AmountShort == 0;

    /// <summary>
    /// 是否可以申請成為特約作家：符合提領條件、還不是特約作家，而且帳號沒有被封鎖
    /// </summary>
    public bool CanApplyProfessional => MeetsConditions && !IsProfessional && !IsBanned;

    /// <summary>
    /// 是否可以撥款：符合提領條件、是特約作家，而且帳號沒有被封鎖
    /// </summary>
    public bool CanWithdraw => MeetsConditions && IsProfessional && !IsBanned;

    /// <summary>
    /// 還沒符合的條件，給畫面顯示「還差什麼」
    /// </summary>
    public IReadOnlyList<string> MissingConditions
    {
        get
        {
            var missing = new List<string>();
            if (IsBanned)
            {
                missing.Add("帳號已被封鎖");
            }

            if (PayersShort > 0)
            {
                missing.Add($"付款人還差 {PayersShort:N0} 位");
            }

            if (AmountShort > 0)
            {
                missing.Add($"可提領金額還差 {AmountShort:N0} In");
            }

            if (!IsProfessional)
            {
                missing.Add("還不是特約作家");
            }

            return missing;
        }
    }
}
