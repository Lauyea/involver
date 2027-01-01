using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services.RoutineWork
{
    /// <summary>
    /// 排程步驟用的交易：同名的步驟一次只有一個在執行。
    /// 整個交易是一個重試單位：排程的連線設定了暫時性錯誤的重試，EF Core 不允許在執行策略之外自己開交易。
    /// 每日排程會補做每週、每月排程漏掉的步驟，兩邊可能在同一時間開始；手動重跑也可能遇到計時器觸發。
    /// </summary>
    public static class RoutineTransaction
    {
        /// <summary>
        /// 等待另一個相同步驟結束的時間上限（毫秒），超過就丟例外、讓這個步驟標記為失敗
        /// </summary>
        private const int LockTimeoutMilliseconds = 60_000;

        /// <summary>
        /// 在交易中執行步驟。取得鎖之後才執行，所以步驟裡「做過了嗎」的判斷看得到另一次執行的結果。
        /// 遇到暫時性錯誤時整個步驟從頭再做一次；提交時斷線、不知道有沒有成功時也會再做，靠同一個判斷避免重複
        /// </summary>
        /// <typeparam name="TResult">步驟的結果</typeparam>
        /// <param name="context">資料庫內容（步驟開始前會清掉追蹤中的實體）</param>
        /// <param name="lockName">鎖的名稱，相同名稱的步驟不會同時執行</param>
        /// <param name="operation">步驟內容，可能執行不只一次</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>步驟的結果</returns>
        public static Task<TResult> ExecuteAsync<TResult>(
            ApplicationDbContext context,
            string lockName,
            Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken = default)
        {
            return context.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    context.ChangeTracker.Clear();
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    await AcquireLockAsync(context, lockName, token);
                    var result = await operation(token);
                    await transaction.CommitAsync(token);
                    return result;
                },
                cancellationToken);
        }

        /// <summary>
        /// 取得 SQL Server 的應用程式鎖，交易結束時自動釋放。測試用的 SQLite 沒有這個功能，同時也只有一個連線，直接略過
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="lockName">鎖的名稱</param>
        /// <param name="cancellationToken">取消權杖</param>
        private static async Task AcquireLockAsync(ApplicationDbContext context, string lockName, CancellationToken cancellationToken)
        {
            if (!context.Database.IsSqlServer())
            {
                return;
            }

            var resource = $"InvolverRoutineWork:{lockName}";
            await context.Database.ExecuteSqlAsync(
                $"""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};
                IF @result < 0 THROW 51000, N'另一個相同的排程步驟還在執行，等待逾時。', 1;
                """,
                cancellationToken);
        }
    }
}
