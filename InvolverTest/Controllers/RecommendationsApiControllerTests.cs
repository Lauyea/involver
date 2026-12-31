using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Controllers;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// 首頁 Feed 的回饋（<see cref="RecommendationsApiController"/>）：曝光的總數，以及不感興趣的對象
    /// </summary>
    [TestFixture]
    public class RecommendationsApiControllerTests
    {
        private const string ReaderId = "reader";
        private const string AuthorId = "author";
        private const int NovelId = 1;
        private const int DeletedNovelId = 2;
        private const int ArticleId = 1;
        private const int AnnouncementId = 2;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            foreach (var (id, seqNo) in new[] { (ReaderId, 1), (AuthorId, 2) })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
            }

            context.Novels.AddRange(
                new Novel { NovelID = NovelId, Title = "小說", Introduction = "介紹", ProfileID = AuthorId },
                new Novel { NovelID = DeletedNovelId, Title = "已刪除", Introduction = "介紹", ProfileID = AuthorId, IsDeleted = true });
            context.Articles.AddRange(
                new Article { ArticleID = ArticleId, Title = "文章", Content = "內容", ProfileID = AuthorId, Type = ArticleType.General },
                new Article { ArticleID = AnnouncementId, Title = "公告", Content = "內容", ProfileID = AuthorId, Type = ArticleType.Announcement });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(RecommendationContentType.Novel, NovelId, true)]
        [TestCase(RecommendationContentType.Article, ArticleId, true)]
        [TestCase(RecommendationContentType.Novel, DeletedNovelId, false)]
        [TestCase(RecommendationContentType.Novel, 999, false)]
        [TestCase(RecommendationContentType.Article, AnnouncementId, false)]
        [TestCase(RecommendationContentType.Article, 999, false)]
        public async Task CreateFeedbackAsync_ByContent_SavesOnlyRecommendableContent(RecommendationContentType type, int contentId, bool saved)
        {
            await using var context = _database.CreateContext();

            var result = await CreateController(context).CreateFeedbackAsync(
                new RecommendationsApiController.ContentRequest { ContentType = type, ContentId = contentId }, CancellationToken.None);

            Assert.That(result, saved ? Is.TypeOf<NoContentResult>() : Is.TypeOf<NotFoundResult>());
            Assert.That(await context.RecommendationFeedbacks.AnyAsync(), Is.EqualTo(saved));
        }

        [Test]
        public async Task CreateImpressionsAsync_OverFeedLimit_StopsRecording()
        {
            var feedId = Guid.NewGuid();
            for (var batch = 0; batch < 3; batch++)
            {
                await using var context = _database.CreateContext();
                var result = await CreateController(context).CreateImpressionsAsync(NewImpressions(feedId, batch), CancellationToken.None);
                Assert.That(result, Is.TypeOf<NoContentResult>());
            }

            await using var verify = _database.CreateContext();
            var controller = CreateController(verify);
            await controller.CreateClickAsync(NewClick(feedId, 9999), CancellationToken.None);
            await controller.CreateClickAsync(NewClick(feedId, 1), CancellationToken.None);
            await controller.CreateClickAsync(NewClick(Guid.NewGuid(), 9999), CancellationToken.None);

            var impressions = await verify.RecommendationImpressions.AsNoTracking().ToListAsync();
            Assert.That(impressions.Count(i => i.FeedRequestId == feedId), Is.EqualTo(RecommendationsApiController.MaxImpressionsPerFeed));
            Assert.That(impressions.Single(i => i.FeedRequestId == feedId && i.ContentId == 1).ClickedAt, Is.Not.Null, "已經記錄的卡片照常記錄點擊");
            Assert.That(impressions.Count(i => i.FeedRequestId != feedId), Is.EqualTo(1), "另一次載入不受影響");
        }

        /// <summary>
        /// 一批內容都不重複的曝光
        /// </summary>
        private static RecommendationsApiController.ImpressionsRequest NewImpressions(Guid feedId, int batch) => new()
        {
            FeedRequestId = feedId,
            Items = Enumerable.Range(1 + batch * RecommendationsApiController.MaxImpressionsPerRequest, RecommendationsApiController.MaxImpressionsPerRequest)
                .Select(id => new RecommendationsApiController.ImpressionItem { ContentType = RecommendationContentType.Novel, ContentId = id, Section = FeedSection.Trending })
                .ToList(),
        };

        /// <summary>
        /// 點擊一張卡片
        /// </summary>
        private static RecommendationsApiController.ClickRequest NewClick(Guid feedId, int contentId) => new()
        {
            FeedRequestId = feedId,
            ContentType = RecommendationContentType.Novel,
            ContentId = contentId,
            Section = FeedSection.Trending,
        };

        /// <summary>
        /// 建立以讀者登入的 API
        /// </summary>
        private static RecommendationsApiController CreateController(ApplicationDbContext context) => new(
            context,
            new UserManager<InvolverUser>(
                new UserStore<InvolverUser>(context),
                Options.Create(new IdentityOptions()),
                new PasswordHasher<InvolverUser>(),
                [],
                [],
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                NullLogger<UserManager<InvolverUser>>.Instance))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, ReaderId)], "Test")),
                },
            },
        };
    }
}
