using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #270：章節是否已發布的判斷與台灣時間換算
    /// </summary>
    [TestFixture]
    public class EpisodePublishingTests
    {
        private const string AuthorId = "author";

        private static readonly DateTime NowUtc = new(2026, 12, 2, 4, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "小說", Introduction = "介紹介紹", ProfileID = AuthorId });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 1, Title = "立即發布", Content = "內容", NovelID = 1, OwnerID = AuthorId },
                new Episode { EpisodeID = 2, Title = "已到時間", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = NowUtc.AddMinutes(-1) },
                new Episode { EpisodeID = 3, Title = "排定中", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = NowUtc.AddHours(1) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task WherePublished_BeforePublishAt_ExcludesScheduledEpisode()
        {
            await using var context = _database.CreateContext();

            var ids = await context.Episodes.WherePublished(NowUtc).Select(e => e.EpisodeID).ToListAsync();

            Assert.That(ids, Is.EquivalentTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task WhereVisible_ForAuthor_IncludesScheduledEpisode()
        {
            await using var context = _database.CreateContext();

            var authorIds = await context.Episodes.WhereVisible(NowUtc, includeScheduled: true).Select(e => e.EpisodeID).ToListAsync();
            var readerIds = await context.Episodes.WhereVisible(NowUtc, includeScheduled: false).Select(e => e.EpisodeID).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(authorIds, Is.EquivalentTo(new[] { 1, 2, 3 }), "作者本人看得到排定中的章節");
                Assert.That(readerIds, Is.EquivalentTo(new[] { 1, 2 }), "其他人看不到");
            });
        }

        [Test]
        public async Task WherePublished_AfterPublishAt_IncludesEpisode()
        {
            await using var context = _database.CreateContext();

            var ids = await context.Episodes.WherePublished(NowUtc.AddHours(1)).Select(e => e.EpisodeID).ToListAsync();

            Assert.That(ids, Is.EquivalentTo(new[] { 1, 2, 3 }), "到了排定的時間就出現");
        }

        [Test]
        public void IsPublished_WithoutPublishAt_ReturnsTrue()
        {
            var episode = new Episode { Title = "章節", Content = "內容" };

            Assert.That(episode.IsPublished(NowUtc), Is.True);
        }

        [Test]
        public void IsPublished_BeforePublishAt_ReturnsFalse()
        {
            var episode = new Episode { Title = "章節", Content = "內容", PublishAt = NowUtc.AddSeconds(1) };

            Assert.That(episode.IsPublished(NowUtc), Is.False);
        }

        [Test]
        public void TaiwanToUtc_WithTaiwanTime_SubtractsEightHours()
        {
            var utc = EpisodePublishing.TaiwanToUtc(new DateTime(2026, 12, 4, 20, 0, 0));

            Assert.Multiple(() =>
            {
                Assert.That(utc, Is.EqualTo(new DateTime(2026, 12, 4, 12, 0, 0)));
                Assert.That(utc.Kind, Is.EqualTo(DateTimeKind.Utc));
            });
        }

        [Test]
        public void UtcToTaiwan_WithUtcTime_AddsEightHours()
        {
            var taiwan = EpisodePublishing.UtcToTaiwan(new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc));

            Assert.That(taiwan, Is.EqualTo(new DateTime(2026, 12, 5, 4, 0, 0)), "跨日也要正確");
        }
    }
}
