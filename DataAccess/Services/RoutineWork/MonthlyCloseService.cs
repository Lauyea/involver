using DataAccess.Data;
using DataAccess.Models.Monitoring;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services.RoutineWork
{
    /// <summary>
    /// 每月結算：彙總已結束月份的 In 幣月結、結算創作者月收入，並把作品、文章與讀者參與的月累計歸零。
    /// 每個方法重跑、晚跑的結果都和準時跑一次相同（月累計歸零晚跑的限制見 <see cref="ResetNovelCoinsAsync"/>）。「月」以台灣時間切分。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class MonthlyCloseService(ApplicationDbContext context)
    {
        /// <summary>
        /// 台灣時間與 UTC 的時差。台灣沒有日光節約時間，固定 +8 小時
        /// </summary>
        private const int TaiwanUtcOffsetHours = 8;

        /// <summary>
        /// UTC 時間所在的台灣月份
        /// </summary>
        /// <param name="utc">UTC 時間</param>
        /// <returns>該月 1 日</returns>
        public static DateOnly ToTaiwanMonth(DateTime utc)
        {
            var taiwan = utc.AddHours(TaiwanUtcOffsetHours);
            return new DateOnly(taiwan.Year, taiwan.Month, 1);
        }

        /// <summary>
        /// 台灣月份開始的 UTC 時間
        /// </summary>
        /// <param name="month">月份（該月 1 日）</param>
        /// <returns>1 日 00:00（台灣時間）的 UTC 時間</returns>
        public static DateTime ToMonthStartUtc(DateOnly month) =>
            month.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-TaiwanUtcOffsetHours);

        /// <summary>
        /// 彙總這個月之前所有還沒有月結的月份，排程失敗漏掉的月份由之後的執行補上。
        /// 上個月每次都檢查有沒有漏掉的交易，更早的月份只補沒有月結的
        /// </summary>
        /// <param name="currentMonth">這個月（1 日），還沒結束，不彙總</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>寫入的月結筆數</returns>
        public async Task<int> SummarizePendingMonthsAsync(DateOnly currentMonth, CancellationToken cancellationToken = default)
        {
            var firstTransactionAt = await context.CoinTransactions.MinAsync(t => (DateTime?)t.CreatedAt, cancellationToken);
            if (firstTransactionAt == null)
            {
                return 0;
            }

            var summarizedMonths = (await context.CoinMonthlyBalances
                    .Select(b => b.Month)
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .ToHashSet();

            // 一個月失敗不擋住其他月份，全部試過再丟例外
            var rows = 0;
            var failures = new List<Exception>();
            var previousMonth = currentMonth.AddMonths(-1);
            for (var month = ToTaiwanMonth(firstTransactionAt.Value); month <= previousMonth; month = month.AddMonths(1))
            {
                if (month != previousMonth && summarizedMonths.Contains(month))
                {
                    continue;
                }

                try
                {
                    rows += await SummarizeMonthAsync(month, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add(new InvalidOperationException($"彙總 {month:yyyy-MM} 的月結失敗。", ex));
                }
            }

            return failures.Count == 0
                ? rows
                : throw new AggregateException($"寫入 {rows} 筆月結，{failures.Count} 個月失敗。", failures);
        }

        /// <summary>
        /// 彙總指定月份的月結。已經有月結時不重寫，除非流水帳的筆數比月結多：
        /// 月底最後一刻的交易可能在彙總之後才提交，重跑時要補進去。
        /// 流水帳比月結少時不動，舊的明細歸檔後月結仍要留著
        /// </summary>
        /// <param name="month">已結束的月份（該月 1 日）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>寫入的月結筆數；不需要彙總時為 0</returns>
        public Task<int> SummarizeMonthAsync(DateOnly month, CancellationToken cancellationToken = default) =>
            RoutineTransaction.ExecuteAsync(
                context,
                "MonthlyClose",
                async token =>
                {
                    var startUtc = ToMonthStartUtc(month);
                    var endUtc = ToMonthStartUtc(month.AddMonths(1));
                    var summarized = await context.CoinMonthlyBalances
                        .Where(b => b.Month == month)
                        .SumAsync(b => b.TransactionCount, token);
                    var recorded = await context.CoinTransactions
                        .CountAsync(t => t.CreatedAt >= startUtc && t.CreatedAt < endUtc, token);

                    return recorded > summarized
                        ? await WriteMonthlyBalancesAsync(month, startUtc, endUtc, token)
                        : 0;
                },
                cancellationToken);

        /// <summary>
        /// 結算創作者月收入：把上個月為止的收入從 Profiles.MonthlyCoins 扣掉，並寫入一筆月結歸零的流水帳。
        /// 準時執行時就是歸零；晚跑或重跑時，這個月已經入帳的收入（流水帳查得到）留著不扣，所以重跑不會再扣一次。
        /// </summary>
        /// <param name="month">這個月（1 日），也就是收入要留下來的月份</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>結算的創作者數</returns>
        public Task<int> SettleCreatorIncomeAsync(DateOnly month, CancellationToken cancellationToken = default) =>
            RoutineTransaction.ExecuteAsync(
                context,
                "MonthlyClose",
                token => SettleAsync(month, token),
                cancellationToken);

        /// <summary>
        /// 把作品的月累計 In 幣歸零，一個月只做一次。
        /// 作品、文章與讀者參與的月累計查不出哪些屬於這個月，補跑時會連同 1 日到補跑當下累積的一起歸零
        /// </summary>
        /// <param name="month">這個月（1 日）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>歸零的筆數；這個月已經歸零過時為 0</returns>
        public Task<int> ResetNovelCoinsAsync(DateOnly month, CancellationToken cancellationToken = default) =>
            RunOncePerMonthAsync(
                "ResetNovelMonthlyCoins",
                month,
                token => context.Novels
                    .Where(n => n.MonthlyCoins != 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(n => n.MonthlyCoins, 0m), token),
                cancellationToken);

        /// <summary>
        /// 把文章的月累計 In 幣歸零，一個月只做一次（補跑的限制同 <see cref="ResetNovelCoinsAsync"/>）
        /// </summary>
        /// <param name="month">這個月（1 日）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>歸零的筆數；這個月已經歸零過時為 0</returns>
        public Task<int> ResetArticleCoinsAsync(DateOnly month, CancellationToken cancellationToken = default) =>
            RunOncePerMonthAsync(
                "ResetArticleMonthlyCoins",
                month,
                token => context.Articles
                    .Where(a => a.MonthlyCoins != 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.MonthlyCoins, 0m), token),
                cancellationToken);

        /// <summary>
        /// 把讀者參與的月累計歸零，一個月只做一次（補跑的限制同 <see cref="ResetNovelCoinsAsync"/>）
        /// </summary>
        /// <param name="month">這個月（1 日）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>歸零的筆數；這個月已經歸零過時為 0</returns>
        public Task<int> ResetInvolvingValuesAsync(DateOnly month, CancellationToken cancellationToken = default) =>
            RunOncePerMonthAsync(
                "ResetInvolvingMonthlyValue",
                month,
                token => context.Involvings
                    .Where(i => i.MonthlyValue != 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.MonthlyValue, 0m), token),
                cancellationToken);

        /// <summary>
        /// 執行一個月只能做一次的步驟，完成紀錄和步驟的寫入在同一個交易
        /// </summary>
        /// <param name="step">步驟名稱（存進資料庫，不要改名，否則這個月會再做一次）</param>
        /// <param name="month">這個月（1 日）</param>
        /// <param name="operation">步驟內容</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>步驟更新的筆數；已經做過時為 0</returns>
        private Task<int> RunOncePerMonthAsync(
            string step,
            DateOnly month,
            Func<CancellationToken, Task<int>> operation,
            CancellationToken cancellationToken) =>
            RoutineTransaction.ExecuteAsync(
                context,
                step,
                async token =>
                {
                    if (await context.RoutineWorkRuns.AnyAsync(r => r.Step == step && r.Period == month, token))
                    {
                        return 0;
                    }

                    var rows = await operation(token);
                    context.RoutineWorkRuns.Add(new RoutineWorkRun { Step = step, Period = month, CompletedAt = DateTime.UtcNow });
                    await context.SaveChangesAsync(token);
                    return rows;
                },
                cancellationToken);

        /// <summary>
        /// 從流水帳彙總指定月份每位使用者、每個幣別的月結，取代該月既有的月結。
        /// 期末餘額取當月最後一筆紀錄的交易後餘額，期初餘額再由期末減去當月淨異動推回
        /// </summary>
        /// <param name="month">月份（該月 1 日）</param>
        /// <param name="startUtc">起始時間（含，UTC）</param>
        /// <param name="endUtc">結束時間（不含，UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>寫入的月結筆數</returns>
        private async Task<int> WriteMonthlyBalancesAsync(DateOnly month, DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken)
        {
            await context.CoinMonthlyBalances
                .Where(b => b.Month == month)
                .ExecuteDeleteAsync(cancellationToken);

            var createdAt = DateTime.UtcNow;
            return await context.Database.ExecuteSqlAsync(
                $"""
                WITH [Monthly] AS (
                    SELECT [ProfileId], [CoinType], [Amount], [BalanceAfter],
                        ROW_NUMBER() OVER (PARTITION BY [ProfileId], [CoinType] ORDER BY [Id] DESC) AS [Rn]
                    FROM [CoinTransactions]
                    WHERE [CreatedAt] >= {startUtc} AND [CreatedAt] < {endUtc}
                )
                INSERT INTO [CoinMonthlyBalances]
                    ([Month], [ProfileId], [CoinType], [OpeningBalance], [Credits], [Debits], [ClosingBalance], [TransactionCount], [CreatedAt])
                SELECT {month}, [ProfileId], [CoinType],
                    MAX(CASE WHEN [Rn] = 1 THEN [BalanceAfter] END) - SUM([Amount]),
                    SUM(CASE WHEN [Amount] > 0 THEN [Amount] ELSE 0 END),
                    SUM(CASE WHEN [Amount] < 0 THEN -[Amount] ELSE 0 END),
                    MAX(CASE WHEN [Rn] = 1 THEN [BalanceAfter] END),
                    COUNT(*),
                    {createdAt}
                FROM [Monthly]
                GROUP BY [ProfileId], [CoinType];
                """,
                cancellationToken);
        }

        /// <summary>
        /// 計算並寫入每位創作者的結算
        /// </summary>
        /// <param name="month">這個月（1 日）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>結算的創作者數</returns>
        private async Task<int> SettleAsync(DateOnly month, CancellationToken cancellationToken)
        {
            // 先用不改變數值的更新鎖住有收入的創作者，到交易結束前不會再有新的收入，下面兩個查詢讀到的才是同一個時間點
            await context.Profiles
                .Where(p => p.MonthlyCoins != 0)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.MonthlyCoins, p => p.MonthlyCoins), cancellationToken);

            var creators = await context.Profiles
                .Where(p => p.MonthlyCoins != 0)
                .Select(p => new { p.ProfileID, p.MonthlyCoins })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (creators.Count == 0)
            {
                return 0;
            }

            var monthStartUtc = ToMonthStartUtc(month);
            var currentIncomes = context.CoinTransactions
                .Where(t => t.CoinType == CoinType.CreatorIncome && t.CreatedAt >= monthStartUtc);

            // decimal 在記憶體加總（SQLite 無法加總 decimal）；準時執行時這個月幾乎還沒有收入
            var thisMonth = (await currentIncomes
                    .Where(t => t.TransactionType != CoinTransactionType.MonthlySettlement)
                    .Select(t => new { t.ProfileId, t.Amount })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .ToLookup(t => t.ProfileId, t => t.Amount);

            var settledKeys = (await currentIncomes
                    .Where(t => t.TransactionType == CoinTransactionType.MonthlySettlement && t.IdempotencyKey != null)
                    .Select(t => t.IdempotencyKey!)
                    .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

            var correlationId = Guid.NewGuid();
            var createdAt = DateTime.UtcNow;
            var settled = 0;
            foreach (var creator in creators)
            {
                // 這個月的淨額是負數（撤回上個月的收入）時，最多扣到 0
                var remaining = Math.Max(0, thisMonth[creator.ProfileID].Sum());
                var amount = creator.MonthlyCoins - remaining;
                var key = $"{CoinTransactionType.MonthlySettlement}:{month:yyyy-MM}:{creator.ProfileID}";
                if (amount <= 0 || settledKeys.Contains(key))
                {
                    continue;
                }

                await context.Profiles
                    .Where(p => p.ProfileID == creator.ProfileID)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.MonthlyCoins, remaining), cancellationToken);
                context.CoinTransactions.Add(new CoinTransaction
                {
                    ProfileId = creator.ProfileID,
                    CoinType = CoinType.CreatorIncome,
                    TransactionType = CoinTransactionType.MonthlySettlement,
                    Amount = -amount,
                    BalanceAfter = remaining,
                    CorrelationId = correlationId,
                    IdempotencyKey = key,
                    Note = "創作者月收入月結歸零",
                    CreatedAt = createdAt,
                });
                settled++;
            }

            await context.SaveChangesAsync(cancellationToken);
            return settled;
        }
    }
}
