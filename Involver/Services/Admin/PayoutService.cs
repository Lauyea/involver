using DataAccess.Data;
using DataAccess.Models.Dashboard;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Admin;

/// <summary>
/// 一位創作者的分潤撥款狀態
/// </summary>
public class CreatorPayoutSummary
{
    /// <summary>
    /// 創作者 ProfileID
    /// </summary>
    public string ProfileId { get; init; }

    /// <summary>
    /// 用戶名
    /// </summary>
    public string UserName { get; init; }

    /// <summary>
    /// 收入累積與提領條件（待撥月份、可提領金額、還差什麼）
    /// </summary>
    public CreatorWithdrawalStatus Withdrawal { get; init; }
}

/// <summary>
/// 標記撥款的結果
/// </summary>
/// <param name="Months">這次標記的月份數</param>
/// <param name="Amount">這次標記的金額</param>
/// <param name="Rejection">沒有標記的原因（例如沒達提領條件）；有標記時為 null</param>
public sealed record PayoutMarkResult(int Months, decimal Amount, string Rejection = null);

/// <summary>
/// 創作者分潤撥款。每月排程把創作者收入彙總到 <see cref="CoinMonthlyBalance"/>（CreatorIncome），
/// 該月的收入合計（Credits）就是應撥金額；標記撥款時每個月份寫入一筆 <see cref="CreatorPayout"/>。
/// 收入持續累積，符合提領條件（<see cref="ICreatorWithdrawalService"/>）、帳號沒有被封鎖的特約作家才能撥款，
/// 而且只撥入帳已滿等待天數的月份（Issue #397）。
/// </summary>
public interface IPayoutService
{
    /// <summary>
    /// 列出所有有收入的創作者的待撥與已撥金額與提領條件，可提領多的排前面
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>撥款狀態</returns>
    Task<List<CreatorPayoutSummary>> GetSummariesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 把創作者所有可提領的月份標記為已撥款，並寫入管理者操作紀錄。
    /// 沒達提領條件、不是特約作家、帳號被封鎖，或可提領金額和預期的不同時不標記，結果寫出原因
    /// </summary>
    /// <param name="profileId">創作者 ProfileID</param>
    /// <param name="expectedAmount">管理員看到並轉帳的可提領金額；頁面開著期間有新的月份到期時會不同</param>
    /// <param name="note">備註（例如轉帳編號）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>標記結果；沒有標記時為 0 個月並附上原因</returns>
    Task<PayoutMarkResult> MarkPaidAsync(string profileId, decimal expectedAmount, string note, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="auditService">管理者操作紀錄</param>
/// <param name="withdrawalService">收入累積與提領條件</param>
/// <param name="timeProvider">撥款時間</param>
public class PayoutService(ApplicationDbContext context, IAdminAuditService auditService, ICreatorWithdrawalService withdrawalService, TimeProvider timeProvider) : IPayoutService
{
    /// <summary>
    /// 撥款備註的長度上限，與資料表欄位一致
    /// </summary>
    private const int NoteMaxLength = 200;

    /// <inheritdoc />
    public async Task<List<CreatorPayoutSummary>> GetSummariesAsync(CancellationToken cancellationToken = default)
    {
        var statuses = await withdrawalService.GetStatusesAsync(cancellationToken);
        var profileIds = statuses.Select(s => s.ProfileId).ToList();

        var names = await context.Profiles
            .Where(p => profileIds.Contains(p.ProfileID))
            .Select(p => new { p.ProfileID, p.UserName })
            .AsNoTracking()
            .ToDictionaryAsync(p => p.ProfileID, p => p.UserName, cancellationToken);

        return statuses
            .Select(s => new CreatorPayoutSummary
            {
                ProfileId = s.ProfileId,
                UserName = names.GetValueOrDefault(s.ProfileId, s.ProfileId),
                Withdrawal = s,
            })
            .OrderByDescending(s => s.Withdrawal.CanWithdraw)
            .ThenByDescending(s => s.Withdrawal.WithdrawableAmount)
            .ThenByDescending(s => s.Withdrawal.UnpaidAmount)
            .ThenBy(s => s.UserName, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<PayoutMarkResult> MarkPaidAsync(string profileId, decimal expectedAmount, string note, CancellationToken cancellationToken = default)
    {
        // 備註欄位最長 200 字，不能只靠瀏覽器的 maxlength
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > NoteMaxLength })
        {
            note = note[..NoteMaxLength];
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 在交易中重新判斷，不信任畫面上的狀態（頁面開著期間可能已經撥過款）
        var status = await withdrawalService.GetStatusAsync(profileId, cancellationToken);
        if (!status.CanWithdraw)
        {
            var reason = status.MissingConditions.Count > 0
                ? $"還沒符合提領條件：{string.Join("、", status.MissingConditions)}。"
                : "沒有可提領的月份。";
            return new PayoutMarkResult(0, 0, reason);
        }

        if (status.WithdrawableAmount != expectedAmount)
        {
            return new PayoutMarkResult(0, 0, $"可提領金額現在是 {status.WithdrawableAmount:#,0.##} 元，和畫面上的 {expectedAmount:#,0.##} 元不同，沒有標記。請確認實際轉帳的金額。");
        }

        var pending = status.WithdrawableMonths.ToList();

        var paidAt = timeProvider.GetUtcNow().UtcDateTime;
        var actorId = (await auditService.AddAsync(
            AdminAuditAction.PayoutMarkedPaid,
            "User",
            profileId,
            before: $"待撥 {pending.Count} 個月：{string.Join("、", pending.Select(p => $"{p.Month:yyyy-MM} {p.Amount:N0}"))}",
            after: $"已撥 {pending.Sum(p => p.Amount):N0}" + (note == null ? string.Empty : $"（{note}）"),
            cancellationToken: cancellationToken)).ActorProfileId;

        context.CreatorPayouts.AddRange(pending.Select(p => new CreatorPayout
        {
            ProfileId = profileId,
            Month = p.Month,
            Amount = p.Amount,
            PaidAt = paidAt,
            PaidByProfileId = actorId,
            Note = note,
        }));

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new PayoutMarkResult(pending.Count, pending.Sum(p => p.Amount));
    }
}
