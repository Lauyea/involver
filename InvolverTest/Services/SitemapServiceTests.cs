using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Services.Sitemap;

using InvolverTest.Infrastructure;

using Microsoft.Extensions.Caching.Memory;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// sitemap 只能收錄未登入訪客看得到的頁面：排除已刪除、封鎖、排定中與付費限定的內容
    /// </summary>
    [TestFixture]
    public class SitemapServiceTests
    {
        private const string AuthorId = "author";

        private static readonly DateTime NowUtc = new(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;
        private readonly List<ApplicationDbContext> _contexts = [];

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _contexts.ForEach(c => c.Dispose());
            _contexts.Clear();
            _database.Dispose();
        }

        [Test]
        public async Task BuildEntriesAsync_WithPublicContent_ReturnsDetailsUrlsWithUpdateTime()
        {
            var updated = new DateTime(2026, 11, 30, 10, 0, 0);
            using (var context = _database.CreateContext())
            {
                AddNovel(context, 1, updated);
                AddEpisode(context, 10, 1, updated);
                AddArticle(context, 20, ArticleType.General, updated);
                AddArticle(context, 21, ArticleType.Announcement, updated);
                context.Series.Add(new Series { SeriesId = 30, ProfileId = AuthorId, Title = "系列", UpdateTime = updated });
                context.SaveChanges();
                var novel = context.Novels.Single(n => n.NovelID == 1);
                novel.SeriesId = 30;
                context.SaveChanges();
            }

            var entries = await CreateService().BuildEntriesAsync(NowUtc);

            Assert.That(entries.Select(e => e.Path), Is.EqualTo(new[]
            {
                "/",
                "/Novels",
                "/Articles",
                "/Announcements",
                "/Novels/Details/1",
                "/Episodes/Details?id=10",
                "/Articles/Details?id=20",
                "/Announcements/Details?id=21",
                "/Series/30",
            }));
            Assert.That(entries.Where(e => e.Path != "/" && e.Path.Contains("Details")).Select(e => e.LastModified), Is.All.EqualTo(updated));
            Assert.That(entries[0].LastModified, Is.Null);
        }

        [Test]
        public async Task BuildEntriesAsync_WithHiddenContent_ExcludesDeletedBlockedAndScheduled()
        {
            using (var context = _database.CreateContext())
            {
                AddNovel(context, 1);
                AddNovel(context, 2, isDeleted: true);
                AddNovel(context, 3, block: true);
                AddEpisode(context, 10, 1);
                AddEpisode(context, 11, 1, isDeleted: true);
                AddEpisode(context, 12, 1, publishAt: NowUtc.AddHours(1));
                AddEpisode(context, 13, 2);
                AddEpisode(context, 14, 3);
                AddArticle(context, 20, ArticleType.General);
                AddArticle(context, 21, ArticleType.General, isDeleted: true);
                AddArticle(context, 22, ArticleType.General, block: true);
                AddArticle(context, 23, ArticleType.Feedback);
                AddArticle(context, 24, ArticleType.Announcement, isDeleted: true);
                context.SaveChanges();
            }

            var paths = (await CreateService().BuildEntriesAsync(NowUtc)).Select(e => e.Path).ToList();

            Assert.That(paths, Does.Contain("/Novels/Details/1"));
            Assert.That(paths, Does.Contain("/Episodes/Details?id=10"));
            Assert.That(paths, Does.Contain("/Articles/Details?id=20"));
            Assert.That(paths, Has.None.Contains("/Novels/Details/2"));
            Assert.That(paths, Has.None.Contains("/Novels/Details/3"));
            Assert.That(paths, Has.None.Matches("id=(11|12|13|14|21|22|23|24)$"));
        }

        [Test]
        public async Task BuildEntriesAsync_WhenScheduledTimeHasPassed_IncludesEpisode()
        {
            using (var context = _database.CreateContext())
            {
                AddNovel(context, 1);
                AddEpisode(context, 10, 1, publishAt: NowUtc.AddMinutes(-1));
                context.SaveChanges();
            }

            var paths = (await CreateService().BuildEntriesAsync(NowUtc)).Select(e => e.Path);

            Assert.That(paths, Does.Contain("/Episodes/Details?id=10"));
        }

        [Test]
        public async Task BuildEntriesAsync_WhenNovelIsPrimeRead_ExcludesLatestPublishedEpisode()
        {
            using (var context = _database.CreateContext())
            {
                AddNovel(context, 1, primeRead: true);
                AddEpisode(context, 10, 1);
                AddEpisode(context, 11, 1);
                // 排定中與已刪除的章節不算「後面還有章節」，第 11 章仍是付費限定的最新一章
                AddEpisode(context, 12, 1, publishAt: NowUtc.AddDays(1));
                AddEpisode(context, 13, 1, isDeleted: true);
                context.SaveChanges();
            }

            var paths = (await CreateService().BuildEntriesAsync(NowUtc)).Select(e => e.Path).ToList();

            Assert.That(paths, Does.Contain("/Episodes/Details?id=10"));
            Assert.That(paths, Has.None.Matches("id=(11|12|13)$"));
        }

        [Test]
        public async Task BuildEntriesAsync_WhenSeriesHasNoPublicWorks_ExcludesSeries()
        {
            using (var context = _database.CreateContext())
            {
                context.Series.Add(new Series { SeriesId = 30, ProfileId = AuthorId, Title = "空的系列" });
                context.Series.Add(new Series { SeriesId = 31, ProfileId = AuthorId, Title = "已刪除", IsDeleted = true });
                context.Series.Add(new Series { SeriesId = 32, ProfileId = AuthorId, Title = "只有封鎖的作品" });
                context.SaveChanges();
                AddNovel(context, 1, block: true);
                AddArticle(context, 20, ArticleType.General);
                context.SaveChanges();
                context.Novels.Single(n => n.NovelID == 1).SeriesId = 32;
                context.Articles.Single(a => a.ArticleID == 20).SeriesId = 31;
                context.SaveChanges();
            }

            var paths = (await CreateService().BuildEntriesAsync(NowUtc)).Select(e => e.Path);

            Assert.That(paths, Has.None.StartsWith("/Series/"));
        }

        [Test]
        public async Task GetEntriesAsync_WhenCalledTwice_ReturnsCachedEntries()
        {
            using var cache = new MemoryCache(new MemoryCacheOptions());
            using (var context = _database.CreateContext())
            {
                AddNovel(context, 1);
                context.SaveChanges();
            }

            using (var context = _database.CreateContext())
            {
                await new SitemapService(context, cache).GetEntriesAsync();
            }

            using (var context = _database.CreateContext())
            {
                AddNovel(context, 2);
                context.SaveChanges();
            }

            using (var context = _database.CreateContext())
            {
                var paths = (await new SitemapService(context, cache).GetEntriesAsync()).Select(e => e.Path);

                Assert.That(paths, Has.None.Contains("/Novels/Details/2"));
            }
        }

        /// <summary>
        /// 建立不共用快取的服務；context 在 TearDown 釋放
        /// </summary>
        private SitemapService CreateService()
        {
            var context = _database.CreateContext();
            _contexts.Add(context);
            return new SitemapService(context, new MemoryCache(new MemoryCacheOptions()));
        }

        /// <summary>
        /// 新增一部小說
        /// </summary>
        private static void AddNovel(ApplicationDbContext context, int id, DateTime? updated = null, bool isDeleted = false, bool block = false, bool primeRead = false)
        {
            context.Novels.Add(new Novel
            {
                NovelID = id,
                Title = $"小說{id}",
                Introduction = "介紹",
                ProfileID = AuthorId,
                UpdateTime = updated ?? DateTime.Now,
                IsDeleted = isDeleted,
                Block = block,
                PrimeRead = primeRead,
            });
        }

        /// <summary>
        /// 新增一個章節
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId, DateTime? updated = null, bool isDeleted = false, DateTime? publishAt = null)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                NovelID = novelId,
                OwnerID = AuthorId,
                Title = $"第{id}章",
                Content = "內容",
                UpdateTime = updated ?? DateTime.Now,
                IsDeleted = isDeleted,
                PublishAt = publishAt,
            });
        }

        /// <summary>
        /// 新增一篇文章（含公告、意見回饋）
        /// </summary>
        private static void AddArticle(ApplicationDbContext context, int id, ArticleType type, DateTime? updated = null, bool isDeleted = false, bool block = false)
        {
            context.Articles.Add(new Article
            {
                ArticleID = id,
                Title = $"文章{id}",
                Content = "內容",
                ProfileID = AuthorId,
                Type = type,
                UpdateTime = updated ?? DateTime.Now,
                IsDeleted = isDeleted,
                Block = block,
            });
        }
    }
}
