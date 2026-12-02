using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverEpisodePublishWork
{
    /// <summary>
    /// Issue #270：排定的章節發布後，把小說的更新時間推進到章節的發布時間，讓「最近更新」排序正確。
    /// 章節本身到了時間就會出現，不靠這個排程；排程延遲只會讓小說的更新時間晚一點更新。
    /// </summary>
    public class InvolverEpisodePublishWork
    {
        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverEpisodePublishWork> _logger;

        /// <summary>
        /// 建立排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，要用建構函式注入）</param>
        public InvolverEpisodePublishWork(ApplicationDbContext context, ILogger<InvolverEpisodePublishWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        /// <summary>
        /// 每 10 分鐘執行一次（第 5、15、25… 分），避開整點的每日、每週、每月排程
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverEpisodePublishWork")]
        public async Task RunAsync([TimerTrigger("0 5/10 * * * *")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            try
            {
                // For use ef core to excute raw SQL
                await _context.Database.ExecuteSqlRawAsync("USE [Involver]", cancellationToken);

                var updated = await new ScheduledEpisodePublisher(_context).UpdateNovelTimesAsync(DateTime.UtcNow, cancellationToken);
                if (updated > 0)
                {
                    _logger.LogInformation($"Scheduled episodes published: updated {updated} novels.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(RoutineLogEventIds.FunctionFailed, ex, "InvolverEpisodePublishWork failed.");
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverEpisodePublishWork), LogLevel.Error, RoutineLogEventIds.FunctionFailed,
                    "InvolverEpisodePublishWork failed.", ex, cancellationToken: cancellationToken);
                // 讓這次執行在 Azure 上標記為失敗
                throw;
            }
        }
    }
}
