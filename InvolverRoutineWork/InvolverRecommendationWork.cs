using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services.Recommendations;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverRecommendationWork
{
    /// <summary>
    /// Issue #238：每小時預先算好會員的推薦，寫入 UserRecommendations。首頁只讀這張表。
    /// 同時算好每部作品的相似作品，寫入 RelatedContents，作品詳細頁只讀這張表。
    /// 每次執行都讀取目前啟用的推薦設定版本。
    /// </summary>
    public class InvolverRecommendationWork
    {
        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverRecommendationWork> _logger;

        /// <summary>
        /// 建立排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，傳進來會是 null，要用建構函式注入）</param>
        public InvolverRecommendationWork(ApplicationDbContext context, ILogger<InvolverRecommendationWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        /// <summary>
        /// 每小時第 15 分執行，避開整點的每日、每週、每月排程
        /// </summary>
        /// <param name="myTimer">計時器資訊</param>
        /// <param name="cancellationToken">取消權杖</param>
        [Function("InvolverRecommendationWork")]
        public async Task RunAsync([TimerTrigger("0 15 * * * *")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            try
            {
                await ComputeAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(RoutineLogEventIds.FunctionFailed, ex, "InvolverRecommendationWork failed.");
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverRecommendationWork), LogLevel.Error, RoutineLogEventIds.FunctionFailed,
                    "InvolverRecommendationWork failed.", ex, cancellationToken: cancellationToken);
                // 讓這次執行在 Azure 上標記為失敗
                throw;
            }
        }

        /// <summary>
        /// 計算並寫入所有會員的推薦
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task ComputeAsync(CancellationToken cancellationToken)
        {
            // For use ef core to excute raw SQL
            await _context.Database.ExecuteSqlRawAsync("USE [Involver]", cancellationToken);
            _context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            var result = await new RecommendationEngine(_context).RunAsync(DateTime.Now, cancellationToken);
            _logger.LogInformation(
                $"Recommendations computed with setting version {result.SettingVersion?.ToString() ?? "default"}: {result.Rows} rows for {result.Users} users, {result.RelatedRows} related-content rows.");
        }
    }
}
