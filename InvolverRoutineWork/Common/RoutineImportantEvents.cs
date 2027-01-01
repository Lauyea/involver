using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models.Monitoring;
using DataAccess.Services;

using Microsoft.Extensions.Logging;

namespace InvolverRoutineWork.Common
{
    /// <summary>
    /// Issue #259：把排程的失敗與警告寫進重要事件，讓管理員後台看得到。
    /// 寫入失敗只寫 Warning，不影響排程本身的結果。
    /// </summary>
    public static class RoutineImportantEvents
    {
        /// <summary>
        /// 寫入一筆排程的重要事件
        /// </summary>
        /// <param name="context">資料庫內容（會先清掉追蹤中的變更，避免把失敗步驟改到一半的資料一起存進去）</param>
        /// <param name="log">記錄器</param>
        /// <param name="functionName">排程名稱，例如 InvolverDailyWork</param>
        /// <param name="level">等級</param>
        /// <param name="eventId">EventId</param>
        /// <param name="message">訊息</param>
        /// <param name="exception">例外</param>
        /// <param name="detail">指紋的額外資訊（例如步驟名稱），讓不同步驟分開記錄</param>
        /// <param name="periodStartUtc">定期檢查的結果才設定：這個時間（UTC）之後已經記錄過同一個事件就略過，重跑時不重複記錄</param>
        /// <param name="cancellationToken">取消權杖</param>
        public static async Task TryRecordAsync(
            ApplicationDbContext context,
            ILogger log,
            string functionName,
            LogLevel level,
            EventId eventId,
            string message,
            Exception exception = null,
            string detail = null,
            DateTime? periodStartUtc = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                context.ChangeTracker.Clear();
                var entry = new ImportantEventEntry
                {
                    Category = ImportantEventIds.CategoryOf(eventId.Id) ?? ImportantEventCategory.RoutineWork,
                    Level = level,
                    EventId = eventId.Id,
                    EventName = eventId.Name,
                    Source = $"InvolverRoutineWork.{functionName}",
                    Message = message,
                    ExceptionType = exception?.GetType().FullName,
                    ExceptionDetail = exception?.ToString(),
                    OccurredAt = DateTime.UtcNow,
                    TraceId = Activity.Current?.TraceId.ToHexString(),
                    FingerprintDetail = detail,
                };
                var recorder = new ImportantEventRecorder(context);
                if (periodStartUtc is { } start)
                {
                    await recorder.RecordOncePerPeriodAsync(entry, start, cancellationToken);
                }
                else
                {
                    await recorder.RecordAsync([entry], cancellationToken);
                }
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Could not write important event of {FunctionName} to the database.", functionName);
            }
        }
    }
}
