using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services.RoutineWork;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverWeeklyWork
{
    public class InvolverWeeklyWork
    {
        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverWeeklyWork> _logger;

        /// <summary>
        /// 建立排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，傳進來會是 null，要用建構函式注入）</param>
        public InvolverWeeklyWork(ApplicationDbContext context, ILogger<InvolverWeeklyWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        /// <summary>
        /// 每週一 00:00 重置每週任務；失敗時記錄重要事件並丟出例外，讓 Azure 將此次執行標記為失敗。
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverWeeklyWork")]
        public async Task RunAsync([TimerTrigger("0 0 0 * * 1")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            try
            {
                await ResetWeeklyMissionsAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(RoutineLogEventIds.FunctionFailed, ex, "InvolverWeeklyWork failed.");
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverWeeklyWork), LogLevel.Error, RoutineLogEventIds.FunctionFailed,
                    "InvolverWeeklyWork failed.", ex, cancellationToken: cancellationToken);
                // 讓這次執行在 Azure 上標記為失敗
                throw;
            }
        }

        /// <summary>
        /// 重置每週任務
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task ResetWeeklyMissionsAsync(CancellationToken cancellationToken)
        {
            _context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            var clock = new RoutineClock(DateTime.UtcNow, TimeZoneInfo.Local);
            int rows = await new MissionResetService(_context).ResetWeeklyAsync(clock.WeekStartUtc, cancellationToken);
            _logger.LogInformation($"Reset weekly missions of {clock.WeekStart:yyyy-MM-dd}, {rows} flags were reset");
        }
    }
}