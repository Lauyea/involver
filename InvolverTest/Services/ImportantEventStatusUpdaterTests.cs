using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Models.Monitoring;

using Involver.Services.Monitoring;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 重要事件的處理狀態變更（後台的單筆按鈕與多選確認）
    /// </summary>
    [TestFixture]
    public class ImportantEventStatusUpdaterTests
    {
        private static readonly DateTime Now = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

        private static readonly ImportantEventHandler Admin = new("admin-profile", "管理員", Now);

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
        public async Task HandleOpenEventsAsync_OpenEvents_MarksAllWithHandler()
        {
            var ids = await SeedAsync(ImportantEventStatus.Open, ImportantEventStatus.Open, ImportantEventStatus.Open);

            using (var context = _database.CreateContext())
            {
                var changed = await ImportantEventStatusUpdater.HandleOpenEventsAsync(
                    context, ids.Take(2), ImportantEventStatus.Acknowledged, Admin, CancellationToken.None);

                Assert.That(changed, Is.EqualTo(2));
            }

            using var verify = _database.CreateContext();
            var events = await verify.ImportantEvents.OrderBy(e => e.Id).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(events[0].Status, Is.EqualTo(ImportantEventStatus.Acknowledged));
                Assert.That(events[0].HandledByProfileId, Is.EqualTo("admin-profile"));
                Assert.That(events[0].HandledByUserName, Is.EqualTo("管理員"));
                Assert.That(events[0].HandledAt, Is.EqualTo(Now));
                Assert.That(events[1].Status, Is.EqualTo(ImportantEventStatus.Acknowledged));
                Assert.That(events[2].Status, Is.EqualTo(ImportantEventStatus.Open));
                Assert.That(events[2].HandledByProfileId, Is.Null);
            });
        }

        [Test]
        public async Task HandleOpenEventsAsync_AlreadyHandledEvent_SkipsAndKeepsOriginalHandler()
        {
            var ids = await SeedAsync(ImportantEventStatus.Open, ImportantEventStatus.Ignored);

            using (var context = _database.CreateContext())
            {
                var changed = await ImportantEventStatusUpdater.HandleOpenEventsAsync(
                    context, ids, ImportantEventStatus.Acknowledged, Admin, CancellationToken.None);

                Assert.That(changed, Is.EqualTo(1));
            }

            using var verify = _database.CreateContext();
            var ignored = await verify.ImportantEvents.SingleAsync(e => e.Id == ids[1]);
            Assert.Multiple(() =>
            {
                Assert.That(ignored.Status, Is.EqualTo(ImportantEventStatus.Ignored));
                Assert.That(ignored.HandledByProfileId, Is.EqualTo("other-profile"));
            });
        }

        [Test]
        public async Task HandleOpenEventsAsync_DuplicateAndMissingIds_CountsOnlyChangedEvents()
        {
            var ids = await SeedAsync(ImportantEventStatus.Open);

            using var context = _database.CreateContext();
            var changed = await ImportantEventStatusUpdater.HandleOpenEventsAsync(
                context, [ids[0], ids[0], 9999], ImportantEventStatus.Ignored, Admin, CancellationToken.None);

            Assert.That(changed, Is.EqualTo(1));
        }

        [Test]
        public async Task HandleOpenEventsAsync_StatusIsOpen_ThrowsArgumentException()
        {
            using var context = _database.CreateContext();

            await Assert.ThrowsAsync<ArgumentException>(() => ImportantEventStatusUpdater.HandleOpenEventsAsync(
                context, [1], ImportantEventStatus.Open, Admin, CancellationToken.None));
        }

        [Test]
        public async Task HandleOpenEventsAsync_TooManyIds_ThrowsArgumentException()
        {
            using var context = _database.CreateContext();
            var ids = Enumerable.Range(1, ImportantEventStatusUpdater.MaxBatchSize + 1).Select(i => (long)i);

            await Assert.ThrowsAsync<ArgumentException>(() => ImportantEventStatusUpdater.HandleOpenEventsAsync(
                context, ids, ImportantEventStatus.Acknowledged, Admin, CancellationToken.None));
        }

        [Test]
        public async Task SetStatusAsync_BackToOpen_ClearsHandler()
        {
            var ids = await SeedAsync(ImportantEventStatus.Acknowledged);

            using (var context = _database.CreateContext())
            {
                var found = await ImportantEventStatusUpdater.SetStatusAsync(
                    context, ids[0], ImportantEventStatus.Open, handler: null!, CancellationToken.None);

                Assert.That(found, Is.True);
            }

            using var verify = _database.CreateContext();
            var stored = await verify.ImportantEvents.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(stored.Status, Is.EqualTo(ImportantEventStatus.Open));
                Assert.That(stored.HandledByProfileId, Is.Null);
                Assert.That(stored.HandledByUserName, Is.Null);
                Assert.That(stored.HandledAt, Is.Null);
            });
        }

        [Test]
        public async Task SetStatusAsync_MissingEvent_ReturnsFalse()
        {
            using var context = _database.CreateContext();

            var found = await ImportantEventStatusUpdater.SetStatusAsync(
                context, 9999, ImportantEventStatus.Acknowledged, Admin, CancellationToken.None);

            Assert.That(found, Is.False);
        }

        /// <summary>
        /// 依序建立指定狀態的事件；已處理的事件處理人是 other-profile
        /// </summary>
        /// <param name="statuses">各筆事件的狀態</param>
        /// <returns>事件 Id（與狀態順序相同）</returns>
        private async Task<long[]> SeedAsync(params ImportantEventStatus[] statuses)
        {
            using var context = _database.CreateContext();
            var events = statuses.Select((status, i) => new ImportantEvent
            {
                Fingerprint = $"fingerprint-{i}",
                Category = ImportantEventCategory.Other,
                Level = LogLevel.Error,
                Source = "Involver.Tests",
                Message = $"message {i}",
                OccurrenceCount = 1,
                FirstOccurredAt = Now.AddHours(-1),
                LastOccurredAt = Now.AddHours(-1),
                Status = status,
                HandledByProfileId = status == ImportantEventStatus.Open ? null : "other-profile",
                HandledByUserName = status == ImportantEventStatus.Open ? null : "其他管理員",
                HandledAt = status == ImportantEventStatus.Open ? null : Now.AddMinutes(-30),
            }).ToList();

            context.ImportantEvents.AddRange(events);
            await context.SaveChangesAsync();
            return events.Select(e => e.Id).ToArray();
        }
    }
}
