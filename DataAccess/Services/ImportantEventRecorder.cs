using System.Security.Cryptography;
using System.Text;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.Monitoring;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DataAccess.Services
{
    /// <summary>
    /// 一筆要寫入的重要事件（一次發生）
    /// </summary>
    public sealed record ImportantEventEntry
    {
        /// <summary>分類</summary>
        public ImportantEventCategory Category { get; init; }

        /// <summary>等級</summary>
        public LogLevel Level { get; init; }

        /// <summary>EventId；沒有指定時是 0</summary>
        public int EventId { get; init; }

        /// <summary>EventId 名稱</summary>
        public string? EventName { get; init; }

        /// <summary>發生位置（logger category）</summary>
        public required string Source { get; init; }

        /// <summary>訊息</summary>
        public required string Message { get; init; }

        /// <summary>例外類型（完整名稱）</summary>
        public string? ExceptionType { get; init; }

        /// <summary>例外內容（含堆疊）</summary>
        public string? ExceptionDetail { get; init; }

        /// <summary>發生時間（UTC）</summary>
        public DateTime OccurredAt { get; init; }

        /// <summary>TraceId（Application Insights 的 operation_Id）</summary>
        public string? TraceId { get; init; }

        /// <summary>使用者 Id</summary>
        public string? UserId { get; init; }

        /// <summary>Request 路徑</summary>
        public string? RequestPath { get; init; }

        /// <summary>
        /// 指紋的額外資訊。一般是 null；需要依內容分開計算的事件才設定，例如壞掉的站內連結用路徑、排程用步驟名稱
        /// </summary>
        public string? FingerprintDetail { get; init; }
    }

    /// <summary>
    /// EventId 範圍與分類的對照。網站（<c>Involver.Common.LogEventIds</c>）與排程
    /// （<c>InvolverRoutineWork.Common.RoutineLogEventIds</c>）的代碼都依這個範圍定義。
    /// </summary>
    public static class ImportantEventIds
    {
        /// <summary>寄信</summary>
        public const int EmailMin = 1000;

        /// <summary>排程工作</summary>
        public const int RoutineWorkMin = 1100;

        /// <summary>安全性</summary>
        public const int SecurityMin = 1200;

        /// <summary>資料庫</summary>
        public const int DatabaseMin = 1300;

        /// <summary>金流</summary>
        public const int PaymentMin = 1400;

        /// <summary>站內連結</summary>
        public const int BrokenLinkMin = 1500;

        /// <summary>
        /// 依 EventId 取得分類；不在任何範圍內時為 null
        /// </summary>
        /// <param name="eventId">EventId</param>
        /// <returns>分類，或 null</returns>
        public static ImportantEventCategory? CategoryOf(int eventId) => eventId switch
        {
            >= EmailMin and < RoutineWorkMin => ImportantEventCategory.Email,
            >= RoutineWorkMin and < SecurityMin => ImportantEventCategory.RoutineWork,
            >= SecurityMin and < DatabaseMin => ImportantEventCategory.Security,
            >= DatabaseMin and < PaymentMin => ImportantEventCategory.Database,
            >= PaymentMin and < BrokenLinkMin => ImportantEventCategory.Payment,
            >= BrokenLinkMin and < 1600 => ImportantEventCategory.BrokenLink,
            _ => null,
        };
    }

    /// <summary>
    /// Issue #259：寫入重要事件。相同指紋只存一筆，再次發生時累加次數、更新最後一次的內容；
    /// 已確認的事件再次發生時回到未處理，已忽略的事件維持已忽略。
    /// 網站的背景寫入與排程工作共用。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class ImportantEventRecorder(ApplicationDbContext context)
    {
        /// <summary>
        /// 計算指紋：EventId、發生位置、例外類型與額外資訊
        /// </summary>
        /// <param name="entry">事件</param>
        /// <returns>64 字元的十六進位 SHA-256</returns>
        public static string ComputeFingerprint(ImportantEventEntry entry)
        {
            var key = $"{entry.EventId}|{entry.Source}|{entry.ExceptionType}|{entry.FingerprintDetail}";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        }

        /// <summary>
        /// 寫入一批事件。同一批裡相同指紋的事件合併成一次更新
        /// </summary>
        /// <param name="entries">事件</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>新增的筆數（不含累加到既有事件的）</returns>
        public async Task<int> RecordAsync(IReadOnlyCollection<ImportantEventEntry> entries, CancellationToken cancellationToken = default)
        {
            if (entries.Count == 0)
            {
                return 0;
            }

            var groups = entries
                .GroupBy(ComputeFingerprint)
                .ToDictionary(g => g.Key, g => g.OrderBy(e => e.OccurredAt).ToList());

            try
            {
                return await UpsertAsync(groups, cancellationToken);
            }
            catch (DbUpdateException)
            {
                // 另一個執行個體同時新增了相同指紋（唯一索引衝突）：重新讀取後再寫一次，這次會變成更新
                context.ChangeTracker.Clear();
                return await UpsertAsync(groups, cancellationToken);
            }
        }

        /// <summary>
        /// 寫入一筆定期檢查的結果，同一個週期只記一次：重跑檢查時不累加次數，也不把已確認的事件改回未處理
        /// </summary>
        /// <param name="entry">事件</param>
        /// <param name="periodStartUtc">這個週期的開始時間（UTC）；相同指紋在這之後已經記錄過就略過</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>有寫入時為 true</returns>
        public async Task<bool> RecordOncePerPeriodAsync(ImportantEventEntry entry, DateTime periodStartUtc, CancellationToken cancellationToken = default)
        {
            var fingerprint = ComputeFingerprint(entry);
            if (await context.ImportantEvents.AnyAsync(e => e.Fingerprint == fingerprint && e.LastOccurredAt >= periodStartUtc, cancellationToken))
            {
                return false;
            }

            await RecordAsync([entry], cancellationToken);
            return true;
        }

        /// <summary>
        /// 刪除最後發生時間早於 <paramref name="cutoffUtc"/> 且已處理（已確認或已忽略）的事件
        /// </summary>
        /// <param name="cutoffUtc">期限（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>刪除的筆數</returns>
        public Task<int> DeleteHandledBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            return context.ImportantEvents
                .Where(e => e.Status != ImportantEventStatus.Open && e.LastOccurredAt < cutoffUtc)
                .ExecuteDeleteAsync(cancellationToken);
        }

        /// <summary>
        /// 新增或更新每個指紋的事件
        /// </summary>
        /// <param name="groups">依指紋分組的事件（依發生時間排序）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>新增的筆數</returns>
        private async Task<int> UpsertAsync(Dictionary<string, List<ImportantEventEntry>> groups, CancellationToken cancellationToken)
        {
            var fingerprints = groups.Keys.ToList();
            var existing = await context.ImportantEvents
                .Where(e => fingerprints.Contains(e.Fingerprint))
                .ToDictionaryAsync(e => e.Fingerprint, cancellationToken);

            // 壞掉的站內連結依路徑各存一筆，但路徑與 Referer 都可以偽造：未處理的筆數到上限就不再新增新的路徑
            var brokenLinkSlots = int.MaxValue;
            if (groups.Any(g => !existing.ContainsKey(g.Key) && g.Value[^1].Category == ImportantEventCategory.BrokenLink))
            {
                var openBrokenLinks = await context.ImportantEvents.CountAsync(
                    e => e.Category == ImportantEventCategory.BrokenLink && e.Status == ImportantEventStatus.Open,
                    cancellationToken);
                brokenLinkSlots = Math.Max(0, Parameters.ImportantEventBrokenLinkMaxOpen - openBrokenLinks);
            }

            var inserted = 0;
            foreach (var (fingerprint, occurrences) in groups)
            {
                var first = occurrences[0];
                var last = occurrences[^1];

                if (!existing.TryGetValue(fingerprint, out var importantEvent))
                {
                    if (last.Category == ImportantEventCategory.BrokenLink)
                    {
                        if (brokenLinkSlots == 0)
                        {
                            continue;
                        }

                        brokenLinkSlots--;
                    }

                    importantEvent = new ImportantEvent
                    {
                        Fingerprint = fingerprint,
                        Source = Truncate(last.Source, 256)!,
                        Message = string.Empty,
                        FirstOccurredAt = first.OccurredAt,
                        OccurrenceCount = 0,
                    };
                    context.ImportantEvents.Add(importantEvent);
                    inserted++;
                }
                else if (importantEvent.Status == ImportantEventStatus.Acknowledged)
                {
                    // 處理過的問題又發生：回到未處理
                    importantEvent.Status = ImportantEventStatus.Open;
                    importantEvent.HandledByProfileId = null;
                    importantEvent.HandledByUserName = null;
                    importantEvent.HandledAt = null;
                }

                importantEvent.OccurrenceCount += occurrences.Count;
                if (last.OccurredAt >= importantEvent.LastOccurredAt)
                {
                    Apply(importantEvent, last);
                }
            }

            await context.SaveChangesAsync(cancellationToken);
            return inserted;
        }

        /// <summary>
        /// 用最後一次發生的內容更新事件
        /// </summary>
        private static void Apply(ImportantEvent importantEvent, ImportantEventEntry entry)
        {
            importantEvent.Category = entry.Category;
            importantEvent.Level = entry.Level;
            importantEvent.EventId = entry.EventId;
            importantEvent.EventName = Truncate(entry.EventName, 128);
            importantEvent.Message = Truncate(entry.Message, ImportantEventLimits.MessageLength) ?? string.Empty;
            importantEvent.ExceptionType = Truncate(entry.ExceptionType, 256);
            importantEvent.ExceptionDetail = Truncate(entry.ExceptionDetail, ImportantEventLimits.ExceptionDetailLength);
            importantEvent.LastOccurredAt = entry.OccurredAt;
            importantEvent.TraceId = Truncate(entry.TraceId, 32);
            importantEvent.UserId = Truncate(entry.UserId, 450);
            importantEvent.RequestPath = Truncate(entry.RequestPath, ImportantEventLimits.RequestPathLength);
        }

        /// <summary>
        /// 超過長度時截斷
        /// </summary>
        /// <param name="value">字串</param>
        /// <param name="maxLength">長度上限</param>
        /// <returns>截斷後的字串</returns>
        private static string? Truncate(string? value, int maxLength)
        {
            return value is null || value.Length <= maxLength ? value : value[..maxLength];
        }
    }
}
