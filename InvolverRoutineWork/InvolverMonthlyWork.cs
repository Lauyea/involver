using System;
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
            var runner = new RoutineStepRunner(
                nameof(InvolverMonthlyWork),
                (stepName, exception) => RecordStepFailureAsync(stepName, exception, cancellationToken));

            await MonthlyCloseSteps.RunAsync(runner, _context, clock, _logger, cancellationToken);

            await runner.RunAsync("Delete old notifications", async token =>
            {
                int rows = await _context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM [dbo].[Notifications] WHERE [CreatedDate] < DATEADD(month, -1, GETDATE());");
                _logger.LogInformation($"Delete notifications that pass a month ago, {rows} rows were deleted");
            }, cancellationToken);

            runner.ThrowIfFailed();
        }

        /// <summary>
        /// 步驟失敗時記錄錯誤與重要事件
        /// </summary>
        /// <param name="stepName">步驟名稱</param>
        /// <param name="exception">例外</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task RecordStepFailureAsync(string stepName, Exception exception, CancellationToken cancellationToken)
        {
            _logger.LogError(RoutineLogEventIds.StepFailed, exception, "InvolverMonthlyWork step failed: {StepName}", stepName);
            await RoutineImportantEvents.TryRecordAsync(
                _context, _logger, nameof(InvolverMonthlyWork), LogLevel.Error, RoutineLogEventIds.StepFailed,
                $"InvolverMonthlyWork step failed: {stepName}", exception, stepName, cancellationToken: cancellationToken);
        }
    }
}
