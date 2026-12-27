using System.Data;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services;

/// <summary>
/// 依創作者中心的收入與作品表現口徑，每位創作者每月發一則站內通知。
/// </summary>
/// <param name="context">資料庫內容</param>
public class CreatorMonthlyReportService(ApplicationDbContext context)
{
    /// <summary>
    /// 月結和月底最後一天的快照完成後，比較已結算月份與前一個月。
    /// </summary>
    /// <param name="month">已結算月份的第一天</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新增的通知數</returns>
    public async Task<int> SendAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var previous = month.AddMonths(-1);
        var end = month.AddMonths(1);
        var income = await context.CoinMonthlyBalances
            .Where(b => b.CoinType == CoinType.CreatorIncome && (b.Month == month || b.Month == previous))
            .Select(b => new { b.ProfileId, b.Month, b.Credits })
            .AsNoTracking()
            .ToDictionaryAsync(b => (b.ProfileId, b.Month), b => b.Credits, cancellationToken);

        // 快照沒有外鍵，已刪除帳號的歷史資料不能用來建立通知。
        var views = await context.DailyContentStats
            .Where(s => s.Date >= previous && s.Date < end && s.Views > 0)
            .Where(s => context.Profiles.Any(p => p.ProfileID == s.OwnerProfileId))
            .GroupBy(s => s.OwnerProfileId)
            .Select(g => new
            {
                Owner = g.Key,
                Current = g.Sum(s => s.Date >= month ? (long)s.Views : 0L),
                Previous = g.Sum(s => s.Date < month ? (long)s.Views : 0L),
            })
            .AsNoTracking()
            .ToDictionaryAsync(v => v.Owner, cancellationToken);

        var recipients = income.Keys
            .Where(key => key.Month == month && income[key] > 0)
            .Select(key => key.ProfileId)
            .Union(views.Values.Where(v => v.Current > 0).Select(v => v.Owner));

        // 用固定的月份前綴辨識同一期月報。檢查與寫入放在同一交易，重跑不打擾已讀者。
        string titlePrefix = FormattableString.Invariant($"{month:yyyy/MM} 創作者月報");
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var sent = await context.Notifications
            .Where(n => n.Type == NotificationType.CreatorMonthlyReport && n.Title != null && n.Title.StartsWith(titlePrefix))
            .Select(n => n.ProfileID)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        int count = 0;
        foreach (var id in recipients.Except(sent))
        {
            decimal credits = income.GetValueOrDefault((id, month));
            decimal creditChange = credits - income.GetValueOrDefault((id, previous));
            var stats = views.GetValueOrDefault(id);
            long total = stats?.Current ?? 0;
            long viewChange = total - (stats?.Previous ?? 0);
            string earnings = FormattableString.Invariant($"收入 {credits:0.####} In 幣（較前月 {creditChange:+0.####;-0.####;持平}）");
            string traffic = FormattableString.Invariant($"瀏覽 {total} 次（較前月 {viewChange:+0;-0;持平}）");
            string title = titlePrefix;
            string excerpt = $"{earnings}，{traffic}";
            if (excerpt.Length > Parameters.NotificationExcerptLength)
            {
                // 數字較長時分開顯示，避免摘要截斷增減值。
                title = $"{titlePrefix}｜{traffic}";
                excerpt = earnings;
            }

            context.Notifications.Add(NotificationBuilder.Create(
                id, NotificationType.CreatorMonthlyReport, title, excerpt, "/Creator/Works", null, now));
            count++;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return count;
    }
}
