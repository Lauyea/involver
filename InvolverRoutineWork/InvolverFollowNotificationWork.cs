using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverFollowNotificationWork
{
    /// <summary>
    /// Issue #295：結束過期或達到上限的投票並通知投票者，再通知追蹤者新章節與新文章。
    /// 立即發布與排定發布的章節都由這裡發通知，最多晚 10 分鐘送到。
    /// </summary>
    public class InvolverFollowNotificationWork
    {
        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverFollowNotificationWork> _logger;

        /// <summary>
        /// 建立排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，要用建構函式注入）</param>
        public InvolverFollowNotificationWork(ApplicationDbContext context, ILogger<InvolverFollowNotificationWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        /// <summary>
        /// 每 10 分鐘執行一次（第 8、18、28… 分），避開整點的每日、每週、每月排程，也和第 5 分開始的章節發布排程錯開。
        /// 先結束投票，讓這次發布的下一集也能找到依據的投票
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverFollowNotificationWork")]
        public async Task RunAsync([TimerTrigger("0 8/10 * * * *")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            try
            {
                // For use ef core to excute raw SQL
                await _context.Database.ExecuteSqlRawAsync("USE [Involver]", cancellationToken);

                var nowUtc = DateTime.UtcNow;
                // Functions 的時區和網站一樣是台灣時間（infra 的 websiteTimeZone），投票期限與通知時間都用伺服器時間
                // 結束投票失敗時，新章節與新文章的通知照常發送，最後再讓這次執行標記為失敗
                var ended = 0;
                ExceptionDispatchInfo votingFailure = null;
                try
                {
                    ended = await new VotingEndService(_context, TimeZoneInfo.Local).EndDueAsync(nowUtc, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    votingFailure = ExceptionDispatchInfo.Capture(ex);
                    _context.ChangeTracker.Clear();
                }

                var result = await new FollowUpdateNotifier(_context, TimeZoneInfo.Local).RunAsync(nowUtc, cancellationToken);
                if (ended > 0 || result.Episodes > 0 || result.Articles > 0)
                {
                    _logger.LogInformation(
                        $"Follow notifications: ended {ended} votings, processed {result.Episodes} episodes and {result.Articles} articles, sent {result.Notifications} notifications.");
                }

                votingFailure?.Throw();
            }
            catch (Exception ex)
            {
                _logger.LogError(RoutineLogEventIds.FunctionFailed, ex, "InvolverFollowNotificationWork failed.");
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverFollowNotificationWork), LogLevel.Error, RoutineLogEventIds.FunctionFailed,
                    "InvolverFollowNotificationWork failed.", ex, cancellationToken: cancellationToken);
                // 讓這次執行在 Azure 上標記為失敗
                throw;
            }
        }
    }
}
