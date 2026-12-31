using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 前端回報觀看時的記錄規則：重複觀看、看不到的內容、公告與章節、個人頁
    /// </summary>
    [TestFixture]
    public class ViewRecordServiceTests
    {
        private const string CreatorId = "creator";
        private const string ReaderId = "reader";
        private const int ArticleId = 1;
        private const int AnnouncementId = 2;
        private const int NovelId = 1;
        private const int EpisodeId = 1;
        private const int ScheduledEpisodeId = 2;

        private SqliteTestDatabase _database = null!;
        private MemoryCache _cache = null!;

        [SetUp]
        public void SetUp()
        {
            _cache = new MemoryCache(new MemoryCacheOptions());
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = CreatorId, UserName = CreatorId });
            context.Users.Add(new InvolverUser { Id = ReaderId, UserName = ReaderId });
            context.Profiles.Add(new Profile { ProfileID = CreatorId, UserName = CreatorId, SeqNo = 1, Views = 10 });
            context.Profiles.Add(new Profile { ProfileID = ReaderId, UserName = ReaderId, SeqNo = 2 });
            context.Articles.Add(new Article { ArticleID = ArticleId, Title = "文章", Content = "內容", ProfileID = CreatorId, TotalViews = 10, DailyView = 3 });
            context.Articles.Add(new Article { ArticleID = AnnouncementId, Title = "公告", Content = "內容", ProfileID = CreatorId, Type = ArticleType.Announcement, TotalViews = 10, DailyView = 3 });
            context.Novels.Add(new Novel { NovelID = NovelId, Title = "創作", Introduction = "介紹", ProfileID = CreatorId, TotalViews = 10, DailyView = 3 });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "內容", NovelID = NovelId, Views = 10 });
            context.Episodes.Add(new Episode { EpisodeID = ScheduledEpisodeId, Title = "第二章", Content = "內容", NovelID = NovelId, Views = 10, PublishAt = DateTime.UtcNow.AddDays(1) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _cache.Dispose();
            _database.Dispose();
        }

        /// <summary>
        /// 建立要測試的服務；同一個測試裡的服務共用快取，和正式環境一樣
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="timeProvider">現在時間；沒有指定時是系統時間</param>
        /// <returns>服務</returns>
        private ViewRecordService CreateService(ApplicationDbContext context, TimeProvider? timeProvider = null)
            => new(context, new ViewCountService(context), _cache, timeProvider ?? TimeProvider.System);

        /// <summary>
        /// 章節、個人頁或公告目前的觀看數（一開始都是 10）
        /// </summary>
        /// <param name="type">對象類型</param>
        /// <returns>觀看數</returns>
        private async Task<int> GetViewsAsync(ViewTargetType type)
        {
            using var context = _database.CreateContext();
            return type switch
            {
                ViewTargetType.Episode => await context.Episodes.Where(e => e.EpisodeID == EpisodeId).Select(e => e.Views).SingleAsync(),
                ViewTargetType.Profile => await context.Profiles.Where(p => p.ProfileID == CreatorId).Select(p => p.Views).SingleAsync(),
                _ => await context.Articles.Where(a => a.ArticleID == AnnouncementId).Select(a => a.TotalViews).SingleAsync(),
            };
        }

        [TestCase(ViewTargetType.Episode, "1")]
        [TestCase(ViewTargetType.Announcement, "2")]
        [TestCase(ViewTargetType.Profile, CreatorId)]
        public async Task RecordAsync_SameViewerWithinAnHour_CountsOnce(ViewTargetType type, string targetId)
        {
            // 每個請求都是新的 DbContext 與服務
            async Task<bool> RecordAsync(string? userId, string sessionId)
            {
                using var context = _database.CreateContext();
                return await CreateService(context).RecordAsync(type, targetId, userId, sessionId);
            }

            var results = new[]
            {
                await RecordAsync(null, "session-1"),
                await RecordAsync(null, "session-1"),
                // 同一個工作階段登入後再看，不重複計算
                await RecordAsync(ReaderId, "session-1"),
                await RecordAsync(ReaderId, "session-2"),
                // 同一位會員換裝置
                await RecordAsync(ReaderId, "session-3"),
                await RecordAsync(null, "session-4"),
            };

            Assert.Multiple(async () =>
            {
                Assert.That(results, Is.EqualTo(new[] { true, false, false, true, false, true }));
                Assert.That(await GetViewsAsync(type), Is.EqualTo(13));
            });
        }

        [Test]
        public async Task RecordAsync_EpisodeAfterRepeatWindow_CountsAgain()
        {
            var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
            using var context = _database.CreateContext();

            foreach (var minutes in new[] { 0, 59, 61 })
            {
                await CreateService(context, new FixedTimeProvider(start.AddMinutes(minutes)))
                    .RecordAsync(ViewTargetType.Episode, EpisodeId.ToString(), null, "session-1");
            }

            // 第 59 分鐘不算，也不會重新起算；第 61 分鐘再算一次
            Assert.That(await GetViewsAsync(ViewTargetType.Episode), Is.EqualTo(12));
        }

        /// <summary>
        /// 重新讀出文章
        /// </summary>
        /// <param name="articleId">文章 ID</param>
        /// <returns>文章</returns>
        private async Task<Article> GetArticleAsync(int articleId)
        {
            using var context = _database.CreateContext();
            return await context.Articles.AsNoTracking().SingleAsync(a => a.ArticleID == articleId);
        }

        [Test]
        public async Task RecordAsync_FirstArticleView_AddsRecordAndIncrementsViews()
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(ViewTargetType.Article, ArticleId.ToString(), ReaderId, "session-1");

            var article = await GetArticleAsync(ArticleId);
            var views = await context.Views.AsNoTracking().ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(counted, Is.True);
                Assert.That(article.TotalViews, Is.EqualTo(11));
                Assert.That(article.DailyView, Is.EqualTo(4));
                Assert.That(views, Has.Count.EqualTo(1));
                Assert.That(views[0].ArticleId, Is.EqualTo(ArticleId));
                Assert.That(views[0].UserId, Is.EqualTo(ReaderId));
                Assert.That(views[0].SessionId, Is.EqualTo("session-1"));
            });
        }

        [Test]
        public async Task RecordAsync_SameSessionWithinAnHour_CountsOnce()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            var first = await service.RecordAsync(ViewTargetType.Article, ArticleId.ToString(), null, "session-1");
            var second = await service.RecordAsync(ViewTargetType.Article, ArticleId.ToString(), null, "session-1");

            var article = await GetArticleAsync(ArticleId);
            Assert.Multiple(() =>
            {
                Assert.That(first, Is.True);
                Assert.That(second, Is.False);
                Assert.That(article.TotalViews, Is.EqualTo(11));
            });
        }

        [Test]
        public async Task RecordAsync_SameMemberInAnotherSessionWithinAnHour_CountsOnce()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            await service.RecordAsync(ViewTargetType.Novel, NovelId.ToString(), ReaderId, "phone");
            var second = await service.RecordAsync(ViewTargetType.Novel, NovelId.ToString(), ReaderId, "laptop");

            Assert.That(second, Is.False);
        }

        [Test]
        public async Task RecordAsync_ViewOlderThanAnHour_CountsAgain()
        {
            using (var seed = _database.CreateContext())
            {
                seed.Views.Add(new View { NovelId = NovelId, SessionId = "session-1", CreateTime = DateTime.Now.AddHours(-2) });
                seed.SaveChanges();
            }

            using var context = _database.CreateContext();
            var counted = await CreateService(context).RecordAsync(ViewTargetType.Novel, NovelId.ToString(), null, "session-1");

            using var verify = _database.CreateContext();
            var novel = await verify.Novels.AsNoTracking().SingleAsync(n => n.NovelID == NovelId);
            Assert.Multiple(() =>
            {
                Assert.That(counted, Is.True);
                Assert.That(novel.TotalViews, Is.EqualTo(11));
                Assert.That(novel.DailyView, Is.EqualTo(4));
            });
        }

        [Test]
        public async Task RecordAsync_DeletedOrBlockedArticle_DoesNotCount()
        {
            using (var seed = _database.CreateContext())
            {
                seed.Articles.Add(new Article { ArticleID = 3, Title = "已刪除", Content = "內容", ProfileID = CreatorId, IsDeleted = true });
                seed.Articles.Add(new Article { ArticleID = 4, Title = "被封鎖", Content = "內容", ProfileID = CreatorId, Block = true });
                seed.SaveChanges();
            }

            using var context = _database.CreateContext();
            var service = CreateService(context);
            var deleted = await service.RecordAsync(ViewTargetType.Article, "3", null, "session-1");
            var blocked = await service.RecordAsync(ViewTargetType.Article, "4", null, "session-1");

            Assert.Multiple(() =>
            {
                Assert.That(deleted, Is.False);
                Assert.That(blocked, Is.False);
                Assert.That(context.Views.Count(), Is.Zero);
            });
        }

        [Test]
        public async Task RecordAsync_Announcement_IncrementsTotalViewsOnlyWithoutRecord()
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(ViewTargetType.Announcement, AnnouncementId.ToString(), null, "session-1");

            var announcement = await GetArticleAsync(AnnouncementId);
            Assert.Multiple(() =>
            {
                Assert.That(counted, Is.True);
                Assert.That(announcement.TotalViews, Is.EqualTo(11));
                Assert.That(announcement.DailyView, Is.EqualTo(3));
                Assert.That(context.Views.Count(), Is.Zero);
            });
        }

        [Test]
        public async Task RecordAsync_AnnouncementTypeWithGeneralArticle_DoesNotCount()
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(ViewTargetType.Announcement, ArticleId.ToString(), null, "session-1");

            Assert.That(counted, Is.False);
            Assert.That((await GetArticleAsync(ArticleId)).TotalViews, Is.EqualTo(10));
        }

        [Test]
        public async Task RecordAsync_PublishedEpisode_CountsEachSession()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            await service.RecordAsync(ViewTargetType.Episode, EpisodeId.ToString(), null, "session-1");
            await service.RecordAsync(ViewTargetType.Episode, EpisodeId.ToString(), null, "session-2");

            using var verify = _database.CreateContext();
            var episode = await verify.Episodes.AsNoTracking().SingleAsync(e => e.EpisodeID == EpisodeId);
            Assert.That(episode.Views, Is.EqualTo(12));
        }

        [Test]
        public async Task RecordAsync_ScheduledEpisode_DoesNotCount()
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(ViewTargetType.Episode, ScheduledEpisodeId.ToString(), null, "session-1");

            using var verify = _database.CreateContext();
            var episode = await verify.Episodes.AsNoTracking().SingleAsync(e => e.EpisodeID == ScheduledEpisodeId);
            Assert.Multiple(() =>
            {
                Assert.That(counted, Is.False);
                Assert.That(episode.Views, Is.EqualTo(10));
            });
        }

        [Test]
        public async Task RecordAsync_Profile_IncrementsViews()
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(ViewTargetType.Profile, CreatorId, null, "session-1");

            using var verify = _database.CreateContext();
            var profile = await verify.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == CreatorId);
            Assert.Multiple(() =>
            {
                Assert.That(counted, Is.True);
                Assert.That(profile.Views, Is.EqualTo(11));
            });
        }

        [TestCase(ViewTargetType.Article, "abc")]
        [TestCase(ViewTargetType.Novel, "0")]
        [TestCase(ViewTargetType.Novel, "999")]
        [TestCase(ViewTargetType.Profile, "nobody")]
        [TestCase(ViewTargetType.Profile, " ")]
        public async Task RecordAsync_UnknownTarget_ReturnsFalse(ViewTargetType type, string targetId)
        {
            using var context = _database.CreateContext();

            var counted = await CreateService(context).RecordAsync(type, targetId, null, "session-1");

            Assert.That(counted, Is.False);
        }
    }
}
