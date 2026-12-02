using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Pages.Creator;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Creator
{
    /// <summary>
    /// 創作者中心寫作分頁（/Creator/Writing）的測試：連載中與已完結分開，章節進度不算已刪除的，排定中的另外計算
    /// </summary>
    [TestFixture]
    public class WritingModelTests
    {
        private const string AuthorId = "author";
        private const string OtherId = "other";

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                foreach (var (id, seqNo) in new[] { (AuthorId, 1), (OtherId, 2) })
                {
                    context.Users.Add(new InvolverUser { Id = id, UserName = id });
                    context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
                }

                context.SaveChanges();
            }

            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(AuthorId);
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OnGetAsync_WithOwnNovels_SplitsOngoingAndCompletedByUpdateTime()
        {
            var now = DateTime.Now;
            using (var context = _database.CreateContext())
            {
                context.Novels.AddRange(
                    NewNovel(1, AuthorId, end: false, now.AddDays(-3)),
                    NewNovel(2, AuthorId, end: false, now.AddDays(-1)),
                    NewNovel(3, AuthorId, end: true, now.AddDays(-2)),
                    NewNovel(4, AuthorId, end: false, now, isDeleted: true),
                    NewNovel(5, OtherId, end: false, now));
                context.SaveChanges();
            }

            using var readContext = _database.CreateContext();
            var page = CreatePage(readContext);

            await page.OnGetAsync(CancellationToken.None);

            Assert.That(page.Ongoing.Select(n => n.NovelId), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(page.Completed.Select(n => n.NovelId), Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public async Task OnGetAsync_WithScheduledAndDeletedEpisodes_CountsOnlyPublishedAsLatest()
        {
            var nowUtc = DateTime.UtcNow;
            using (var context = _database.CreateContext())
            {
                context.Novels.Add(NewNovel(1, AuthorId, end: false, DateTime.Now));
                context.Episodes.AddRange(
                    NewEpisode(1, publishAt: null),
                    NewEpisode(2, publishAt: nowUtc.AddHours(-1)),
                    NewEpisode(3, publishAt: null, isDeleted: true),
                    NewEpisode(4, publishAt: nowUtc.AddDays(2)),
                    NewEpisode(5, publishAt: nowUtc.AddDays(1)),
                    NewEpisode(6, publishAt: nowUtc.AddDays(3), isDeleted: true));
                context.SaveChanges();
            }

            using var readContext = _database.CreateContext();
            var page = CreatePage(readContext);

            await page.OnGetAsync(CancellationToken.None);

            var novel = page.Ongoing.Single();
            Assert.That(novel.PublishedCount, Is.EqualTo(2));
            Assert.That(novel.ScheduledCount, Is.EqualTo(2));
            Assert.That(novel.LatestEpisodeId, Is.EqualTo(2));
            Assert.That(novel.LatestEpisodeTitle, Is.EqualTo("第 2 章"));
            Assert.That(novel.NextPublishAtUtc, Is.EqualTo(nowUtc.AddDays(1)).Within(TimeSpan.FromSeconds(1)));
        }

        [Test]
        public async Task OnGetAsync_WhenNovelHasNoEpisodes_ReturnsNoLatestEpisode()
        {
            using (var context = _database.CreateContext())
            {
                context.Novels.Add(NewNovel(1, AuthorId, end: false, DateTime.Now));
                context.SaveChanges();
            }

            using var readContext = _database.CreateContext();
            var page = CreatePage(readContext);

            await page.OnGetAsync(CancellationToken.None);

            var novel = page.Ongoing.Single();
            Assert.That(novel.PublishedCount, Is.Zero);
            Assert.That(novel.ScheduledCount, Is.Zero);
            Assert.That(novel.LatestEpisodeId, Is.Null);
            Assert.That(novel.NextPublishAtUtc, Is.Null);
        }

        /// <summary>
        /// 建立小說
        /// </summary>
        /// <param name="id">小說 ID</param>
        /// <param name="profileId">作者</param>
        /// <param name="end">是否已完結</param>
        /// <param name="updateTime">更新時間</param>
        /// <param name="isDeleted">是否已刪除</param>
        /// <returns>小說</returns>
        private static Novel NewNovel(int id, string profileId, bool end, DateTime updateTime, bool isDeleted = false) => new()
        {
            NovelID = id,
            Title = $"小說 {id}",
            Introduction = "介紹",
            ProfileID = profileId,
            End = end,
            UpdateTime = updateTime,
            IsDeleted = isDeleted,
        };

        /// <summary>
        /// 在小說 1 底下建立章節
        /// </summary>
        /// <param name="id">章節 ID</param>
        /// <param name="publishAt">排定的發布時間（UTC）；null 代表立即發布</param>
        /// <param name="isDeleted">是否已刪除</param>
        /// <returns>章節</returns>
        private static Episode NewEpisode(int id, DateTime? publishAt, bool isDeleted = false) => new()
        {
            EpisodeID = id,
            Title = $"第 {id} 章",
            Content = "內容",
            NovelID = 1,
            OwnerID = AuthorId,
            PublishAt = publishAt,
            IsDeleted = isDeleted,
        };

        /// <summary>
        /// 建立作者本人瀏覽的寫作分頁
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>頁面</returns>
        private WritingModel CreatePage(ApplicationDbContext context)
        {
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());

            return new WritingModel(context, _userManager)
            {
                PageContext = new PageContext(actionContext),
            };
        }
    }
}
