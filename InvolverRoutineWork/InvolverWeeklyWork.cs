using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverWeeklyWork
{
    public class InvolverWeeklyWork
    {
        private readonly ApplicationDbContext _context;

        public InvolverWeeklyWork(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 每週一 00:00 重置每週任務；失敗時記錄重要事件並丟出例外，讓 Azure 將此次執行標記為失敗。
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="log">記錄器</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverWeeklyWork")]
        public async Task RunAsync([TimerTrigger("0 0 0 * * 1")] TimerInfo myTimer, ILogger log, CancellationToken cancellationToken)
        {
            try
            {
                await ResetWeeklyMissionsAsync(log, cancellationToken);
            }
            catch (Exception ex)
            {
                log.LogError(RoutineLogEventIds.FunctionFailed, ex, "InvolverWeeklyWork failed.");
                await RoutineImportantEvents.TryRecordAsync(
                    _context, log, nameof(InvolverWeeklyWork), LogLevel.Error, RoutineLogEventIds.FunctionFailed,
                    "InvolverWeeklyWork failed.", ex, cancellationToken: cancellationToken);
                // 讓這次執行在 Azure 上標記為失敗
                throw;
            }
        }

        /// <summary>
        /// 重置每週任務
        /// </summary>
        /// <param name="log">記錄器</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task ResetWeeklyMissionsAsync(ILogger log, CancellationToken cancellationToken)
        {
            // For use ef core to excute raw SQL
            await _context.Database.ExecuteSqlRawAsync("USE [Involver]", cancellationToken);

            var text = "UPDATE [dbo].[Missions] " +
                        "SET [WatchArticle] = 'False'" +
                        ",[Vote] = 'False'" +
                        ",[LeaveComment] = 'False'" +
                        ",[ViewAnnouncement] = 'False'" +
                        ",[ShareCreation] = 'False'" +
                        ",[BeAgreed] = 'False'" +
                        ",[CompleteOtherMissions] = 'False';";

            int rows = await _context.Database.ExecuteSqlRawAsync(text, cancellationToken);

            log.LogInformation($"Reset weekly missions, {rows} rows were updated");
        }
    }
}