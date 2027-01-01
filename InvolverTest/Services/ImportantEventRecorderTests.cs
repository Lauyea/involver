using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Models.Monitoring;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #259：重要事件的寫入（相同指紋合併、狀態變化）與清除
    /// </summary>
    [TestFixture]
    public class ImportantEventRecorderTests
    {
        private static readonly DateTime Now = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task RecordAsync_SameFingerprintInOneBatch_StoresOneRowWithCountAndLatestContent()
        {
            using (var context = _database.CreateContext())
            {
                var inserted = await new ImportantEventRecorder(context).RecordAsync(
                [
                    Entry("first", Now.AddMinutes(-10), traceId: "aaaa"),
                    Entry("second", Now, traceId: "bbbb"),
                ]);

                Assert.That(inserted, Is.EqualTo(1));
            }

            using var verify = _database.CreateContext();
            var stored = await verify.ImportantEvents.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(stored.OccurrenceCount, Is.EqualTo(2));
                Assert.That(stored.Message, Is.EqualTo("second"));
                Assert.That(stored.TraceId, Is.EqualTo("bbbb"));
                Assert.That(stored.FirstOccurredAt, Is.EqualTo(Now.AddMinutes(-10)));
                Assert.That(stored.LastOccurredAt, Is.EqualTo(Now));
                Assert.That(stored.Status, Is.EqualTo(ImportantEventStatus.Open));
            });
        }

        [Test]
        public async Task RecordOncePerPeriodAsync_WhenRunAgainInSamePeriod_KeepsCountAndHandledStatus()
        {
            using var context = _database.CreateContext();
            var recorder = new ImportantEventRecorder(context);
            await recorder.RecordOncePerPeriodAsync(Entry("first", Now), Now.AddHours(-1));
            await context.ImportantEvents.ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, ImportantEventStatus.Acknowledged));
            context.ChangeTracker.Clear();

            var repeated = await recorder.RecordOncePerPeriodAsync(Entry("again", Now.AddMinutes(5)), Now.AddHours(-1));
            var sameDay = await context.ImportantEvents.AsNoTracking().SingleAsync();
            context.ChangeTracker.Clear();
            var nextDay = await recorder.RecordOncePerPeriodAsync(Entry("next day", Now.AddDays(1)), Now.AddHours(23));
            var later = await context.ImportantEvents.AsNoTracking().SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(repeated, Is.False);
                Assert.That(sameDay.OccurrenceCount, Is.EqualTo(1));
                Assert.That(sameDay.Status, Is.EqualTo(ImportantEventStatus.Acknowledged));
                Assert.That(nextDay, Is.True);
                Assert.That(later.OccurrenceCount, Is.EqualTo(2));
                Assert.That(later.Status, Is.EqualTo(ImportantEventStatus.Open));
            });
        }

        [Test]
        public async Task RecordAsync_DifferentExceptionType_StoresSeparateRows()
        {
            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync(
                [
                    Entry("a", Now, exceptionType: "System.TimeoutException"),
                    Entry("b", Now, exceptionType: "System.InvalidOperationException"),
                ]);
            }

            using var verify = _database.CreateContext();
            Assert.That(await verify.ImportantEvents.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task RecordAsync_DifferentFingerprintDetail_StoresSeparateRows()
        {
            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync(
                [
                    Entry("404", Now, detail: "/novels/1"),
                    Entry("404", Now, detail: "/novels/2"),
                ]);
            }

            using var verify = _database.CreateContext();
            Assert.That(await verify.ImportantEvents.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task RecordAsync_OpenBrokenLinksAtLimit_SkipsNewPathsButCountsExisting()
        {
            using (var context = _database.CreateContext())
            {
                for (var i = 0; i < Parameters.ImportantEventBrokenLinkMaxOpen - 1; i++)
                {
                    context.ImportantEvents.Add(new ImportantEvent
                    {
                        Fingerprint = $"seed-{i}",
                        Category = ImportantEventCategory.BrokenLink,
                        Source = "Involver.Tests",
                        Message = "404",
                        FirstOccurredAt = Now,
                        LastOccurredAt = Now,
                        OccurrenceCount = 1,
                    });
                }

                await context.SaveChangesAsync();
            }

            using (var context = _database.CreateContext())
            {
                // 只剩一個名額：兩個新路徑只會新增一個
                var inserted = await new ImportantEventRecorder(context).RecordAsync(
                [
                    BrokenLink("/new-1"),
                    BrokenLink("/new-2"),
                ]);
                Assert.That(inserted, Is.EqualTo(1));
            }

            using (var context = _database.CreateContext())
            {
                // 已存在的路徑照樣累計
                await new ImportantEventRecorder(context).RecordAsync([BrokenLink("/new-1")]);
            }

            using var verify = _database.CreateContext();
            var brokenLinks = await verify.ImportantEvents.CountAsync(e => e.Category == ImportantEventCategory.BrokenLink);
            var newOne = await verify.ImportantEvents.SingleAsync(e => e.Fingerprint == ImportantEventRecorder.ComputeFingerprint(BrokenLink("/new-1")));
            Assert.Multiple(() =>
            {
                Assert.That(brokenLinks, Is.EqualTo(Parameters.ImportantEventBrokenLinkMaxOpen));
                Assert.That(newOne.OccurrenceCount, Is.EqualTo(2));
            });
        }

        [Test]
        public async Task RecordAsync_AcknowledgedEventOccursAgain_ReopensAndClearsHandler()
        {
            await SeedAsync(ImportantEventStatus.Acknowledged);

            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync([Entry("again", Now)]);
            }

            using var verify = _database.CreateContext();
            var stored = await verify.ImportantEvents.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(stored.Status, Is.EqualTo(ImportantEventStatus.Open));
                Assert.That(stored.HandledByProfileId, Is.Null);
                Assert.That(stored.HandledAt, Is.Null);
                Assert.That(stored.OccurrenceCount, Is.EqualTo(2));
                Assert.That(stored.Message, Is.EqualTo("again"));
            });
        }

        [Test]
        public async Task RecordAsync_IgnoredEventOccursAgain_StaysIgnoredAndCounts()
        {
            await SeedAsync(ImportantEventStatus.Ignored);

            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync([Entry("again", Now)]);
            }

            using var verify = _database.CreateContext();
            var stored = await verify.ImportantEvents.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(stored.Status, Is.EqualTo(ImportantEventStatus.Ignored));
                Assert.That(stored.HandledByProfileId, Is.EqualTo("admin"));
                Assert.That(stored.OccurrenceCount, Is.EqualTo(2));
            });
        }

        [Test]
        public async Task RecordAsync_LongMessage_TruncatesToColumnLength()
        {
            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync([Entry(new string('x', 3000), Now)]);
            }

            using var verify = _database.CreateContext();
            var stored = await verify.ImportantEvents.SingleAsync();
            Assert.That(stored.Message, Has.Length.EqualTo(ImportantEventLimits.MessageLength));
        }

        [Test]
        public async Task DeleteHandledBeforeAsync_OldHandledEvents_DeletesOnlyThose()
        {
            using (var context = _database.CreateContext())
            {
                context.ImportantEvents.AddRange(
                    Stored("old-open", ImportantEventStatus.Open, Now.AddDays(-100)),
                    Stored("old-ack", ImportantEventStatus.Acknowledged, Now.AddDays(-100)),
                    Stored("old-ignored", ImportantEventStatus.Ignored, Now.AddDays(-100)),
                    Stored("new-ack", ImportantEventStatus.Acknowledged, Now.AddDays(-10)));
                await context.SaveChangesAsync();
            }

            int deleted;
            using (var context = _database.CreateContext())
            {
                deleted = await new ImportantEventRecorder(context).DeleteHandledBeforeAsync(Now.AddDays(-90));
            }

            using var verify = _database.CreateContext();
            var remaining = await verify.ImportantEvents.Select(e => e.Fingerprint).OrderBy(f => f).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(deleted, Is.EqualTo(2));
                Assert.That(remaining, Is.EqualTo(new[] { "new-ack", "old-open" }));
            });
        }

        [Test]
        public void CategoryOf_EventIdRanges_ReturnsCategory()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ImportantEventIds.CategoryOf(1001), Is.EqualTo(ImportantEventCategory.Email));
                Assert.That(ImportantEventIds.CategoryOf(1110), Is.EqualTo(ImportantEventCategory.RoutineWork));
                Assert.That(ImportantEventIds.CategoryOf(1201), Is.EqualTo(ImportantEventCategory.Security));
                Assert.That(ImportantEventIds.CategoryOf(1300), Is.EqualTo(ImportantEventCategory.Database));
                Assert.That(ImportantEventIds.CategoryOf(1499), Is.EqualTo(ImportantEventCategory.Payment));
                Assert.That(ImportantEventIds.CategoryOf(1501), Is.EqualTo(ImportantEventCategory.BrokenLink));
                Assert.That(ImportantEventIds.CategoryOf(0), Is.Null);
                Assert.That(ImportantEventIds.CategoryOf(1600), Is.Null);
            });
        }

        /// <summary>
        /// 寫入一筆事件，再改成指定的處理狀態（處理人 admin）
        /// </summary>
        /// <param name="status">處理狀態</param>
        private async Task SeedAsync(ImportantEventStatus status)
        {
            using (var context = _database.CreateContext())
            {
                await new ImportantEventRecorder(context).RecordAsync([Entry("first", Now.AddHours(-1))]);
            }

            using var update = _database.CreateContext();
            var stored = await update.ImportantEvents.SingleAsync();
            stored.Status = status;
            stored.HandledByProfileId = "admin";
            stored.HandledAt = Now.AddMinutes(-30);
            await update.SaveChangesAsync();
        }

        /// <summary>
        /// 建立一筆資料庫分類的 Error 事件
        /// </summary>
        /// <param name="message">訊息</param>
        /// <param name="occurredAt">發生時間</param>
        /// <param name="exceptionType">例外類型</param>
        /// <param name="traceId">TraceId</param>
        /// <param name="detail">指紋的額外資訊</param>
        /// <returns>事件</returns>
        private static ImportantEventEntry Entry(
            string message,
            DateTime occurredAt,
            string? exceptionType = "System.TimeoutException",
            string? traceId = null,
            string? detail = null) => new()
            {
                Category = ImportantEventCategory.Database,
                Level = LogLevel.Error,
                Source = "Involver.Tests",
                Message = message,
                ExceptionType = exceptionType,
                OccurredAt = occurredAt,
                TraceId = traceId,
                FingerprintDetail = detail,
            };

        /// <summary>
        /// 建立一筆站內連結壞掉的事件（依路徑分開）
        /// </summary>
        /// <param name="path">壞掉的路徑</param>
        /// <returns>事件</returns>
        private static ImportantEventEntry BrokenLink(string path) => new()
        {
            Category = ImportantEventCategory.BrokenLink,
            Level = LogLevel.Warning,
            EventId = 1501,
            Source = "Involver.Services.Monitoring.BrokenLinkLoggingMiddleware",
            Message = $"Broken internal link: {path}",
            OccurredAt = Now,
            RequestPath = path,
            FingerprintDetail = path,
        };

        /// <summary>
        /// 建立一筆已存在資料庫的事件
        /// </summary>
        /// <param name="fingerprint">指紋</param>
        /// <param name="status">處理狀態</param>
        /// <param name="lastOccurredAt">最後發生時間</param>
        /// <returns>事件</returns>
        private static ImportantEvent Stored(string fingerprint, ImportantEventStatus status, DateTime lastOccurredAt) => new()
        {
            Fingerprint = fingerprint,
            Source = "Involver.Tests",
            Message = fingerprint,
            Status = status,
            FirstOccurredAt = lastOccurredAt,
            LastOccurredAt = lastOccurredAt,
            OccurrenceCount = 1,
        };
    }
}
