using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services.RoutineWork;

using Microsoft.Extensions.Logging;

namespace InvolverRoutineWork.Common
{
    /// <summary>
    /// 每月結算的步驟。每月排程在 1 日執行，每日排程也會執行一次來補做漏掉的步驟；已經做過的步驟不會有任何寫入。
    /// </summary>
    public static class MonthlyCloseSteps
    {
        /// <summary>
        /// 執行所有步驟
        /// </summary>
        /// <param name="runner">步驟執行器</param>
        /// <param name="context">資料庫內容</param>
        /// <param name="clock">這次執行的時間</param>
        /// <param name="logger">記錄器</param>
        /// <param name="cancellationToken">取消權杖</param>
        public static async Task RunAsync(
            RoutineStepRunner runner,
            ApplicationDbContext context,
            RoutineClock clock,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var service = new MonthlyCloseService(context);

            // 先彙總已結束月份的流水帳，再結算創作者收入；結算紀錄的時間落在本月，不影響上個月的月結
            var summarized = await runner.RunAsync("Summarize coin monthly balances", async token =>
            {
                int rows = await service.SummarizePendingMonthsAsync(clock.Month, token);
                logger.LogInformation($"Summarize coin monthly balances before {clock.Month:yyyy-MM}, {rows} rows were inserted");
            }, cancellationToken);

            await runner.RunAsync("Reset article monthly coins", async token =>
            {
                int rows = await service.ResetArticleCoinsAsync(clock.Month, token);
                logger.LogInformation($"Update article monthly coins, {rows} rows were updated");
            }, cancellationToken);

            await runner.RunAsync("Reset involving monthly value", async token =>
            {
                int rows = await service.ResetInvolvingValuesAsync(clock.Month, token);
                logger.LogInformation($"Update involving monthly value, {rows} rows were updated");
            }, cancellationToken);

            await runner.RunAsync("Reset novel monthly coins", async token =>
            {
                int rows = await service.ResetNovelCoinsAsync(clock.Month, token);
                logger.LogInformation($"Update novel monthly coins, {rows} rows were updated");
            }, cancellationToken);

            const string settleStep = "Settle profile monthly coins";
            if (!summarized)
            {
                // 月結還沒寫入就扣掉本月累計，創作者會兩邊都看不到這筆收入；留到明天和月結一起補
                runner.Skip(settleStep);
                return;
            }

            await runner.RunAsync(settleStep, async token =>
            {
                int rows = await service.SettleCreatorIncomeAsync(clock.Month, token);
                logger.LogInformation($"Settle profile monthly coins, {rows} rows were updated");
            }, cancellationToken);
        }
    }
}
