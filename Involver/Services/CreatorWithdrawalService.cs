using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 創作者收入的累積與提領條件（Issue #397）。撥款清單、創作者收入頁與成為特約作家頁共用同一套判斷。
/// </summary>
public interface ICreatorWithdrawalService
{
    /// <summary>
    /// 取得一位創作者的收入累積與提領條件
    /// </summary>
    /// <param name="profileId">創作者 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>提領狀態；沒有任何收入時金額與人數都是 0</returns>
    Task<CreatorWithdrawalStatus> GetStatusAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得所有有收入（已月結、已撥款或本月累計中）的創作者的提領狀態
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>提領狀態，順序不固定</returns>
    Task<List<CreatorWithdrawalStatus>> GetStatusesAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="timeProvider">目前時間，判斷入帳是否已滿等待天數</param>
public class CreatorWithdrawalService(ApplicationDbContext context, TimeProvider timeProvider) : ICreatorWithdrawalService
{
    /// <summary>
    /// 月結的「月」以台灣時間切分（見 <see cref="CoinMonthlyBalance"/>）
    /// </summary>
    private const int TaiwanUtcOffsetHours = 8;

    /// <inheritdoc />
    public async Task<CreatorWithdrawalStatus> GetStatusAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profileId);
        var statuses = await LoadAsync(profileId, cancellationToken);
        return statuses.Single();
    }

    /// <inheritdoc />
    public Task<List<CreatorWithdrawalStatus>> GetStatusesAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(null, cancellationToken);

    /// <summary>
    /// 月份可以提領的時間：該月（台灣時間）最後一天入帳的收入也滿 <see cref="Parameters.PayoutHoldDays"/> 天
    /// </summary>
    /// <param name="month">月份（該月 1 日）</param>
    /// <returns>可以提領的時間（UTC）</returns>
    public static DateTime GetWithdrawableAtUtc(DateOnly month)
    {
        var monthEndUtc = DateTime.SpecifyKind(month.AddMonths(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc)
            .AddHours(-TaiwanUtcOffsetHours);
        return monthEndUtc.AddDays(Parameters.PayoutHoldDays);
    }

    /// <summary>
    /// 讀取創作者的月結收入、撥款紀錄、本月收入與付款人數，組成提領狀態
    /// </summary>
    /// <param name="profileId">只讀這位創作者；null 時讀所有有收入的創作者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>提領狀態</returns>
    private async Task<List<CreatorWithdrawalStatus>> LoadAsync(string profileId, CancellationToken cancellationToken)
    {
        // decimal 在記憶體加總（SQLite 無法加總 decimal）；資料量是創作者數 × 月數
        var incomes = await context.CoinMonthlyBalances
            .Where(b => profileId == null || b.ProfileId == profileId)
            .Where(b => b.CoinType == CoinType.CreatorIncome && b.Credits > 0)
            .Select(b => new { b.ProfileId, b.Month, b.Credits })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var payouts = await context.CreatorPayouts
            .Where(p => profileId == null || p.ProfileId == profileId)
            .Select(p => new { p.ProfileId, p.Month, p.Amount, p.PaidAt })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var current = await context.Profiles
            .Where(p => profileId == null || p.ProfileID == profileId)
            .Where(p => p.MonthlyCoins > 0)
            .Select(p => new { p.ProfileID, p.MonthlyCoins })
            .AsNoTracking()
            .ToDictionaryAsync(p => p.ProfileID, p => p.MonthlyCoins, cancellationToken);

        var ids = incomes.Select(i => i.ProfileId)
            .Concat(payouts.Select(p => p.ProfileId))
            .Concat(current.Keys)
            .Distinct()
            .ToList();

        // 指定的創作者即使還沒有收入也回傳狀態（特約作家身分、離門檻還差多少）
        if (profileId != null && !ids.Contains(profileId))
        {
            ids.Add(profileId);
        }

        if (ids.Count == 0)
        {
            return [];
        }

        // 分潤只來自實體 In 幣（虛擬 In 幣投票不分潤），付款人記在 CounterpartyProfileId；自己贊助自己不算
        var payers = await context.CoinTransactions
            .Where(t => ids.Contains(t.ProfileId))
            .Where(t => t.CoinType == CoinType.CreatorIncome
                && t.TransactionType == CoinTransactionType.RevenueShare
                && t.Amount > 0
                && t.CounterpartyProfileId != null
                && t.CounterpartyProfileId != t.ProfileId)
            .Select(t => new { t.ProfileId, t.CounterpartyProfileId })
            .Distinct()
            .GroupBy(t => t.ProfileId)
            .Select(g => new { ProfileId = g.Key, Count = g.Count() })
            .AsNoTracking()
            .ToDictionaryAsync(g => g.ProfileId, g => g.Count, cancellationToken);

        var accounts = await context.Profiles
            .Where(p => ids.Contains(p.ProfileID))
            .Select(p => new { p.ProfileID, p.Professional, p.Banned })
            .AsNoTracking()
            .ToDictionaryAsync(p => p.ProfileID, p => (p.Professional, p.Banned), cancellationToken);

        var paidMonths = payouts.Select(p => (p.ProfileId, p.Month)).ToHashSet();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        return ids
            .Select(id => Build(
                id,
                accounts.GetValueOrDefault(id),
                payers.GetValueOrDefault(id),
                incomes
                    .Where(i => i.ProfileId == id && !paidMonths.Contains((id, i.Month)))
                    .OrderBy(i => i.Month)
                    .Select(i =>
                    {
                        var withdrawableAt = GetWithdrawableAtUtc(i.Month);
                        return new UnpaidIncomeMonth(i.Month, i.Credits, withdrawableAt, nowUtc >= withdrawableAt);
                    })
                    .ToList(),
                payouts.Where(p => p.ProfileId == id).Select(p => (p.Amount, p.PaidAt)).ToList(),
                current.GetValueOrDefault(id)))
            .ToList();
    }

    /// <summary>
    /// 組成提領狀態
    /// </summary>
    /// <param name="profileId">創作者 ProfileID</param>
    /// <param name="account">是否為特約作家、是否被封鎖</param>
    /// <param name="payerCount">不同付款人數</param>
    /// <param name="unpaidMonths">已月結、還沒撥款的月份</param>
    /// <param name="payouts">撥款紀錄的金額與時間</param>
    /// <param name="currentMonthIncome">本月累計中的收入</param>
    /// <returns>提領狀態</returns>
    private static CreatorWithdrawalStatus Build(
        string profileId,
        (bool Professional, bool Banned) account,
        int payerCount,
        List<UnpaidIncomeMonth> unpaidMonths,
        List<(decimal Amount, DateTime PaidAt)> payouts,
        decimal currentMonthIncome) => new()
        {
            ProfileId = profileId,
            IsProfessional = account.Professional,
            IsBanned = account.Banned,
            PayerCount = payerCount,
            UnpaidMonths = unpaidMonths,
            CurrentMonthIncome = currentMonthIncome,
            PaidAmount = payouts.Sum(p => p.Amount),
            LastPaidAt = payouts.Count > 0 ? payouts.Max(p => p.PaidAt) : null,
        };
}
