using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services.RoutineWork;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverMonthlyWork
{
    /// <summary>
    /// 每月排程：彙總上個月的 In 幣月結、結算創作者月收入、重置月累計的 In 幣與參與值，並清除一個月前的通知。
    /// </summary>
    public class InvolverMonthlyWork
    {
        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverMonthlyWork> _logger;

        /// <summary>
        /// 建立每月排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，傳進來會是 null，要用建構函式注入）</param>
        public InvolverMonthlyWork(ApplicationDbContext context, ILogger<InvolverMonthlyWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        /// <summary>
        /// 每月 1 日 00:00 執行。每個步驟各自執行，其中一步失敗不會跳過後面的步驟；
        /// 最後若有任何步驟失敗則丟出例外，讓 Azure 將此次執行標記為失敗。
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverMonthlyWork")]
        public async Task RunAsync([TimerTrigger("0 0 0 1 * *")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            // 更新整張表可能超過預設 30 秒
            _context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            var clock = new RoutineClock(DateTime.UtcNow, TimeZoneInfo.Local);
            var service = new MonthlyCloseService(_context);
            var failedSteps = new List<string>();

            // 先彙總上個月的流水帳，再結算創作者收入；結算紀錄的時間落在本月，不影響上個月的月結
            await RunStepAsync("Summarize coin monthly balances", failedSteps, cancellationToken, async () =>
            {
                var month = clock.Month.AddMonths(-1);
                int rows = await service.SummarizeMonthAsync(month, cancellationToken);
                _logger.LogInformation($"Summarize coin monthly balances of {month:yyyy-MM}, {rows} rows were inserted");
            });

            await RunStepAsync("Reset article monthly coins", failedSteps, cancellationToken, async () =>
            {
                int rows = await service.ResetArticleCoinsAsync(clock.Month, cancellationToken);
                _logger.LogInformation($"Update article monthly coins, {rows} rows were updated");
            });

            await RunStepAsync("Reset involving monthly value", failedSteps, cancellationToken, async () =>
            {
                int rows = await service.ResetInvolvingValuesAsync(clock.Month, cancellationToken);
                _logger.LogInformation($"Update involving monthly value, {rows} rows were updated");
            });

            await RunStepAsync("Reset novel monthly coins", failedSteps, cancellationToken, async () =>
            {
                int rows = await service.ResetNovelCoinsAsync(clock.Month, cancellationToken);
                _logger.LogInformation($"Update novel monthly coins, {rows} rows were updated");
            });

            await RunStepAsync("Settle profile monthly coins", failedSteps, cancellationToken, async () =>
            {
                int rows = await service.SettleCreatorIncomeAsync(clock.Month, cancellationToken);
                _logger.LogInformation($"Settle profile monthly coins, {rows} rows were updated");
            });

            await RunStepAsync("Delete old notifications", failedSteps, cancellationToken, async () =>
            {
                int rows = await _context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM [dbo].[Notifications] WHERE [CreatedDate] < DATEADD(month, -1, GETDATE());");
                _logger.LogInformation($"Delete notifications that pass a month ago, {rows} rows were deleted");
            });

            if (failedSteps.Count > 0)
            {
                // 讓這次執行在 Azure 上標記為失敗，才看得到問題
                throw new InvalidOperationException($"InvolverMonthlyWork failed steps: {string.Join(", ", failedSteps)}");
            }
        }

        /// <summary>
        /// 執行單一步驟，失敗時記錄錯誤與重要事件並記下步驟名稱，不中斷後續步驟。
        /// </summary>
        /// <param name="stepName">步驟名稱</param>
        /// <param name="failedSteps">失敗步驟清單</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <param name="step">步驟內容</param>
        private async Task RunStepAsync(string stepName, List<string> failedSteps, CancellationToken cancellationToken, Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception ex)
            {
                failedSteps.Add(stepName);
                _logger.LogError(RoutineLogEventIds.StepFailed, ex, "InvolverMonthlyWork step failed: {StepName}", stepName);
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverMonthlyWork), LogLevel.Error, RoutineLogEventIds.StepFailed,
                    $"InvolverMonthlyWork step failed: {stepName}", ex, stepName, cancellationToken: cancellationToken);
            }
        }
    }
}
