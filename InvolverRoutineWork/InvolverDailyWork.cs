using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services;
using DataAccess.Services.Abuse;
using DataAccess.Services.Recommendations;

using InvolverRoutineWork.Common;

using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvolverDailyWork
{
    public class InvolverDailyWork
    {
        /// <summary>
        /// 每批刪除的觀看紀錄筆數。分批刪除可避免單一 DELETE 鎖太多資料列或超過指令逾時。
        /// </summary>
        private const int DeleteBatchSize = 5000;

        private readonly ApplicationDbContext _context;

        private readonly ILogger<InvolverDailyWork> _logger;

        /// <summary>
        /// 建立排程。
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="logger">記錄器（isolated worker 不支援把 ILogger 當成函式參數，傳進來會是 null，要用建構函式注入）</param>
        public InvolverDailyWork(ApplicationDbContext context, ILogger<InvolverDailyWork> logger)
        {
            _context = context;
            _logger = logger;
        }

        [Function("InvolverDailyWork")]
        public async Task RunAsync([TimerTrigger("0 0 0 * * *")] TimerInfo myTimer, CancellationToken cancellationToken)
        {
            // For use ef core to excute raw SQL
            await _context.Database.ExecuteSqlRawAsync("USE [Involver]", cancellationToken: cancellationToken);

            // 刪除大量舊資料可能超過預設 30 秒
            _context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            // 每個步驟各自執行，其中一步失敗不會讓後面的步驟被跳過
            var failedSteps = new List<string>();

            // 快照的瀏覽數取自 DailyView，必須在歸零之前寫入
            const string snapshotStep = "Write daily snapshot";
            await RunStepAsync(snapshotStep, failedSteps, cancellationToken, async () =>
            {
                var date = SnapshotWindow.PreviousDay(DateTime.Now);
                var result = await new DailySnapshotService(_context).WriteSnapshotAsync(date);
                _logger.LogInformation($"Write daily snapshot of {date:yyyy-MM-dd}, {result.ContentCount} content rows were inserted.");
            });

            if (failedSteps.Contains(snapshotStep))
            {
                // 快照失敗時不歸零：今天的瀏覽數會併入明天，但不會遺失
                failedSteps.Add("Reset daily views (skipped)");
                _logger.LogWarning("Daily snapshot failed, daily views are not reset.");
            }
            else
            {
                await RunStepAsync("Reset daily views", failedSteps, cancellationToken, async () =>
                {
                    var resetViewsSql = "UPDATE [dbo].[Articles] SET [DailyView] = 0; UPDATE [dbo].[Novels] SET [DailyView] = 0;";
                    int resetViewsRows = await _context.Database.ExecuteSqlRawAsync(resetViewsSql);
                    _logger.LogInformation($"Reset daily views, {resetViewsRows} rows were updated (includes both articles and novels).");
                });
            }

            await RunStepAsync("Reset daily login mission", failedSteps, cancellationToken, async () =>
            {
                var resetMissionSql = "UPDATE [dbo].[Missions] SET [DailyLogin] = 'False';";
                int missionRows = await _context.Database.ExecuteSqlRawAsync(resetMissionSql);
                _logger.LogInformation($"Update missions, {missionRows} rows were updated");
            });

            await RunStepAsync("Delete old view records", failedSteps, cancellationToken, async () =>
            {
                int deletedViewRows = await DeleteOldViewRecordsAsync(DateTime.Now.AddDays(Parameters.ViewRecordDays));
                _logger.LogInformation($"Delete old view records, {deletedViewRows} rows were deleted.");
            });

            await RunStepAsync("Delete old recommendation impressions", failedSteps, cancellationToken, async () =>
            {
                var cutoff = DateTime.UtcNow.AddDays(-DataAccess.Common.Parameters.RecommendationImpressionRetentionDays);
                int deletedImpressionRows = await DeleteOldImpressionsAsync(cutoff);
                _logger.LogInformation($"Delete old recommendation impressions, {deletedImpressionRows} rows were deleted.");
            });

            await RunStepAsync("Delete expired unconfirmed users", failedSteps, cancellationToken, () => DeleteExpiredUnconfirmedUsersAsync(cancellationToken));

            await RunStepAsync("Check unconfirmed ratio", failedSteps, cancellationToken, () => CheckUnconfirmedRatioAsync(cancellationToken));

            await RunStepAsync("Check abuse suspects", failedSteps, cancellationToken, () => CheckAbuseAsync(cancellationToken));

            await RunStepAsync("Delete handled important events", failedSteps, cancellationToken, async () =>
            {
                var cutoff = DateTime.UtcNow.AddDays(-DataAccess.Common.Parameters.ImportantEventRetentionDays);
                int deleted = await new ImportantEventRecorder(_context).DeleteHandledBeforeAsync(cutoff, cancellationToken);
                _logger.LogInformation(
                    RoutineLogEventIds.ImportantEventsPurged,
                    "Delete handled important events last occurred before {Cutoff:u}, {DeletedCount} rows were deleted.",
                    cutoff,
                    deleted);
            });

            await RunStepAsync("Delete expired previews", failedSteps, cancellationToken, async () =>
            {
                var cutoff = DateTime.UtcNow.AddDays(-DataAccess.Common.Parameters.PreviewRetentionDays);
                int deleted = await new PreviewPurgeService(_context).PurgeAsync(cutoff, cancellationToken);
                _logger.LogInformation(
                    RoutineLogEventIds.PreviewsPurged,
                    "Delete previews expired or revoked before {Cutoff:u}, {DeletedCount} rows were deleted.",
                    cutoff,
                    deleted);
            });

            if (failedSteps.Count > 0)
            {
                // 讓這次執行在 Azure 上標記為失敗，才看得到問題
                throw new InvalidOperationException($"InvolverDailyWork failed steps: {string.Join(", ", failedSteps)}");
            }
        }

        /// <summary>
        /// 分批刪除早於指定時間的觀看紀錄，直到沒有可刪的資料為止。
        /// </summary>
        /// <param name="cutoff">刪除早於此時間的紀錄</param>
        /// <returns>總共刪除的筆數</returns>
        private async Task<int> DeleteOldViewRecordsAsync(DateTime cutoff)
        {
            int totalDeleted = 0;
            int deleted;

            do
            {
                // 插值字串會轉成 SQL 參數，不會有 SQL injection 或日期格式問題
                deleted = await _context.Database.ExecuteSqlAsync(
                    $"DELETE TOP ({DeleteBatchSize}) FROM [dbo].[Views] WHERE [CreateTime] < {cutoff}");
                totalDeleted += deleted;
            }
            while (deleted == DeleteBatchSize);

            return totalDeleted;
        }

        /// <summary>
        /// 分批刪除早於指定時間的 Feed 曝光紀錄，直到沒有可刪的資料為止。
        /// </summary>
        /// <param name="cutoff">刪除早於此時間（UTC）的紀錄</param>
        /// <returns>總共刪除的筆數</returns>
        private async Task<int> DeleteOldImpressionsAsync(DateTime cutoff)
        {
            int totalDeleted = 0;
            int deleted;

            do
            {
                deleted = await _context.Database.ExecuteSqlAsync(
                    $"DELETE TOP ({DeleteBatchSize}) FROM [dbo].[RecommendationImpressions] WHERE [ShownAt] < {cutoff}");
                totalDeleted += deleted;
            }
            while (deleted == DeleteBatchSize);

            return totalDeleted;
        }

        /// <summary>
        /// Issue #258：刪除註冊超過保留天數仍未驗證 Email、也沒有 Profile 的帳號。
        /// 保留天數讀取 Functions 設定 <c>UnconfirmedUserRetentionDays</c>，沒有設定時是 30 天。
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task DeleteExpiredUnconfirmedUsersAsync(CancellationToken cancellationToken)
        {
            var setting = Environment.GetEnvironmentVariable("UnconfirmedUserRetentionDays");
            if (!UnconfirmedUserPurgeService.TryParseRetentionDays(setting, out var retentionDays))
            {
                _logger.LogWarning(
                    RoutineLogEventIds.UnconfirmedUserRetentionInvalid,
                    "UnconfirmedUserRetentionDays \"{Setting}\" is not a positive integer, use {RetentionDays} days.",
                    setting,
                    retentionDays);
            }

            var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
            var maxDeletions = DataAccess.Common.Parameters.UnconfirmedUserPurgeMaxPerRun;
            var result = await new UnconfirmedUserPurgeService(_context).PurgeAsync(cutoff, maxDeletions, cancellationToken);

            if (result.SkippedOverLimit)
            {
                _logger.LogWarning(
                    RoutineLogEventIds.UnconfirmedUserPurgeOverLimit,
                    "{CandidateCount} unconfirmed users registered before {Cutoff:u} exceed the limit of {MaxDeletions}, no users were deleted.",
                    result.CandidateCount,
                    cutoff,
                    maxDeletions);
                // 讓這個步驟標記為失敗，整次執行在 Azure 上才會顯示失敗，不會每天默默略過
                throw new InvalidOperationException($"Unconfirmed users exceed the purge limit of {maxDeletions}.");
            }

            _logger.LogInformation(
                RoutineLogEventIds.UnconfirmedUsersPurged,
                "Delete expired unconfirmed users, {DeletedCount} of {CandidateCount} users registered before {Cutoff:u} were deleted.",
                result.DeletedCount,
                result.CandidateCount,
                cutoff);
        }

        /// <summary>
        /// 檢查可疑帳號與觀看集中的作品（Issue #327）。有未封鎖的可疑帳號或這類作品時寫一筆重要事件，讓管理員到後台「可疑帳號」確認。
        /// 每天檢查，短時間大量領獎的觀察時數（預設 24 小時）才能涵蓋每一天；同一個事件會合併成發生次數
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task CheckAbuseAsync(CancellationToken cancellationToken)
        {
            var settings = (await RecommendationEngine.LoadActiveSettingsAsync(_context, cancellationToken)).Settings;
            var report = await new AbuseAnomalyDetector(_context).DetectAsync(settings, DateTime.UtcNow, DateTime.Now, cancellationToken);
            var suspects = report.OpenSuspectCount;
            var viewConcentrations = report.ViewConcentrations.Count;
            _logger.LogInformation($"Abuse check: {suspects} open suspects, {viewConcentrations} view concentrations");
            if (suspects == 0 && viewConcentrations == 0)
            {
                return;
            }

            var message = $"發現 {suspects} 個可疑帳號（短時間大量領獎 {report.RewardBursts.Count} 個帳號、集中註冊 {report.Clusters.Count} 群、"
                + $"新帳號集中投票 {report.VoteConcentrations.Count} 個選項）、未登入觀看集中的作品 {viewConcentrations} 部，請到後台「可疑帳號」確認。";
            await RoutineImportantEvents.TryRecordAsync(
                _context, _logger, nameof(InvolverDailyWork), LogLevel.Warning, RoutineLogEventIds.AbuseSuspectsFound,
                message, cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Issue #259：檢查近 7 天新帳號的未驗證比例，偏高時寫 Warning 並記錄重要事件。
        /// 比例偏高通常代表驗證信寄不出去或被擋下（SendGrid 帳號審查期間 API 照樣回 202）。
        /// 最近一小時註冊的帳號可能還沒收信，不列入計算。
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task CheckUnconfirmedRatioAsync(CancellationToken cancellationToken)
        {
            var to = DateTime.UtcNow.AddHours(-1);
            var from = to.AddDays(-DataAccess.Common.Parameters.UnconfirmedRatioWindowDays);
            var result = await new UnconfirmedRatioService(_context).CheckAsync(from, to, cancellationToken);

            if (!result.IsHigh)
            {
                _logger.LogInformation(
                    "Unconfirmed ratio of users registered in the last {Days} days: {UnconfirmedCount}/{TotalCount}.",
                    DataAccess.Common.Parameters.UnconfirmedRatioWindowDays,
                    result.UnconfirmedCount,
                    result.TotalCount);
                return;
            }

            var message = $"{result.UnconfirmedCount} of {result.TotalCount} users registered in the last "
                + $"{DataAccess.Common.Parameters.UnconfirmedRatioWindowDays} days have not confirmed their email ({result.Ratio:P0}). "
                + "Check whether confirmation emails are delivered.";
            _logger.LogWarning(RoutineLogEventIds.UnconfirmedRatioHigh, message);
            await RoutineImportantEvents.TryRecordAsync(
                _context, _logger, nameof(InvolverDailyWork), LogLevel.Warning, RoutineLogEventIds.UnconfirmedRatioHigh, message,
                cancellationToken: cancellationToken);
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
                _logger.LogError(RoutineLogEventIds.StepFailed, ex, "InvolverDailyWork step failed: {StepName}", stepName);
                await RoutineImportantEvents.TryRecordAsync(
                    _context, _logger, nameof(InvolverDailyWork), LogLevel.Error, RoutineLogEventIds.StepFailed,
                    $"InvolverDailyWork step failed: {stepName}", ex, stepName, cancellationToken);
            }
        }
    }
}
