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
    /// Issue #270：排定的章節發布後，排程把小說的更新時間推進到發布時間
    /// </summary>
    [TestFixture]
    public class ScheduledEpisodePublisherTests
    {
        private const string AuthorId = "author";

        private static readonly DateTime NowUtc = new(2026, 12, 2, 4, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// 小說原本的更新時間（網站的當地時間）
        /// </summary>
        private static readonly DateTime NovelUpdatedAt = new(2026, 11, 30, 9, 0, 0);

        /// <summary>
        /// 排定章節的發布時間換成網站當地時間後的值（存在章節的 UpdateTime）
        /// </summary>
        private static readonly DateTime EpisodePublishedAtLocal = new(2026, 12, 2, 11, 50, 0);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "小說", Introduction = "介紹介紹", ProfileID = AuthorId, UpdateTime = NovelUpdatedAt });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task UpdateNovelTimesAsync_WhenEpisodeDue_MovesNovelUpdateTime()
        {
            await AddEpisodeAsync(publishAtUtc: NowUtc.AddMinutes(-10), updateTime: EpisodePublishedAtLocal);

            int updated;
            await using (var context = _database.CreateContext())
            {
                updated = await new ScheduledEpisodePublisher(context).UpdateNovelTimesAsync(NowUtc);
            }

            Assert.That(updated, Is.EqualTo(1));
            Assert.That(await GetNovelUpdateTimeAsync(), Is.EqualTo(EpisodePublishedAtLocal));
        }

        [Test]
        public async Task UpdateNovelTimesAsync_WhenEpisodeNotDue_KeepsNovelUpdateTime()
        {
            await AddEpisodeAsync(publishAtUtc: NowUtc.AddMinutes(10), updateTime: EpisodePublishedAtLocal);

            await using (var context = _database.CreateContext())
            {
                Assert.That(await new ScheduledEpisodePublisher(context).UpdateNovelTimesAsync(NowUtc), Is.Zero);
            }

            Assert.That(await GetNovelUpdateTimeAsync(), Is.EqualTo(NovelUpdatedAt), "還沒發布的章節不能讓小說排到最近更新");
        }

        [Test]
        public async Task UpdateNovelTimesAsync_WhenNovelUpdatedLater_DoesNotMoveBackwards()
        {
            await AddEpisodeAsync(publishAtUtc: NowUtc.AddMinutes(-10), updateTime: NovelUpdatedAt.AddDays(-1));

            await using (var context = _database.CreateContext())
            {
                Assert.That(await new ScheduledEpisodePublisher(context).UpdateNovelTimesAsync(NowUtc), Is.Zero);
            }

            Assert.That(await GetNovelUpdateTimeAsync(), Is.EqualTo(NovelUpdatedAt));
        }

        [Test]
        public async Task UpdateNovelTimesAsync_RunTwice_UpdatesOnce()
        {
            await AddEpisodeAsync(publishAtUtc: NowUtc.AddMinutes(-10), updateTime: EpisodePublishedAtLocal);

            await using var context = _database.CreateContext();
            var publisher = new ScheduledEpisodePublisher(context);

            Assert.That(await publisher.UpdateNovelTimesAsync(NowUtc), Is.EqualTo(1));
            Assert.That(await publisher.UpdateNovelTimesAsync(NowUtc.AddMinutes(10)), Is.Zero, "可以重複執行");
        }

        [Test]
        public async Task UpdateNovelTimesAsync_WhenEpisodeDeleted_KeepsNovelUpdateTime()
        {
            await AddEpisodeAsync(publishAtUtc: NowUtc.AddMinutes(-10), updateTime: EpisodePublishedAtLocal, isDeleted: true);

            await using (var context = _database.CreateContext())
            {
                Assert.That(await new ScheduledEpisodePublisher(context).UpdateNovelTimesAsync(NowUtc), Is.Zero);
            }

            Assert.That(await GetNovelUpdateTimeAsync(), Is.EqualTo(NovelUpdatedAt));
        }

        /// <summary>
        /// 新增一個排定發布的章節
        /// </summary>
        /// <param name="publishAtUtc">排定的發布時間（UTC）</param>
        /// <param name="updateTime">章節的更新時間（網站當地時間）</param>
        /// <param name="isDeleted">是否已刪除</param>
        private async Task AddEpisodeAsync(DateTime publishAtUtc, DateTime updateTime, bool isDeleted = false)
        {
            await using var context = _database.CreateContext();
            context.Episodes.Add(new Episode
            {
                Title = "第一章",
                Content = "內容",
                NovelID = 1,
                OwnerID = AuthorId,
                PublishAt = publishAtUtc,
                UpdateTime = updateTime,
                IsDeleted = isDeleted,
            });
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 讀出小說目前的更新時間
        /// </summary>
        /// <returns>小說的更新時間</returns>
        private async Task<DateTime> GetNovelUpdateTimeAsync()
        {
            await using var context = _database.CreateContext();
            return await context.Novels
                .Where(n => n.NovelID == 1)
                .Select(n => n.UpdateTime)
                .SingleAsync();
        }
    }
}
