using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Controllers;
using Involver.Services.ContentLists;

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
    /// ContentListsApiController 與 LikesApiController 的測試（Issue #286）：
    /// 未登入回 401、別人的私人清單回 404、公開清單不能改（403）、公告不能喜歡（404）
    /// </summary>
    [TestFixture]
    public class ContentListsApiControllerTests
    {
        private const string OwnerId = "owner";
        private const string OtherId = "other";
        private const int NovelId = 1;
        private const int AnnouncementId = 11;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            foreach (var (id, seqNo) in new[] { (OwnerId, 1), (OtherId, 2) })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
            }

            context.Novels.Add(new Novel { NovelID = NovelId, Title = "測試創作", Introduction = "介紹", ProfileID = OtherId });
            context.Articles.Add(new Article
            {
                ArticleID = AnnouncementId,
                Title = "公告",
                Content = "內容",
                ProfileID = OtherId,
                Type = ArticleType.Announcement,
            });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        /// <summary>
        /// 建立帳號管理（controller 只用它取出登入者 ID）
        /// </summary>
        private static UserManager<InvolverUser> CreateUserManager(ApplicationDbContext context) => new(
            new UserStore<InvolverUser>(context),
            Options.Create(new IdentityOptions()),
            new PasswordHasher<InvolverUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<InvolverUser>>.Instance);

        /// <summary>
        /// 以指定使用者登入的 HTTP 內容；userId 為 null 時是未登入
        /// </summary>
        private static ControllerContext CreateControllerContext(string? userId)
        {
            var identity = userId == null
                ? new ClaimsIdentity()
                : new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test");
            return new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
        }

        /// <summary>
        /// 建立以指定使用者登入的清單 API
        /// </summary>
        private static ContentListsApiController CreateListsController(ApplicationDbContext context, string? userId) =>
            new(new ContentListService(context), CreateUserManager(context)) { ControllerContext = CreateControllerContext(userId) };

        /// <summary>
        /// 建立以指定使用者登入的喜歡 API
        /// </summary>
        private static LikesApiController CreateLikesController(ApplicationDbContext context, string? userId) =>
            new(new ContentListService(context), CreateUserManager(context)) { ControllerContext = CreateControllerContext(userId) };

        /// <summary>
        /// 建立擁有者的自訂清單，回傳清單 ID
        /// </summary>
        private async Task<int> CreateListAsync(ContentListVisibility visibility)
        {
            await using var context = _database.CreateContext();
            var result = await new ContentListService(context).CreateAsync(
                OwnerId,
                new ContentListInput { Title = "我的清單", Visibility = visibility });
            return result.Id!.Value;
        }

        /// <summary>
        /// 加入清單的作品：測試小說
        /// </summary>
        private static ContentListsApiController.ItemRequest NovelItem() =>
            new() { ContentType = RecommendationContentType.Novel, ContentId = NovelId };

        [Test]
        public async Task CreateListAsync_WhenSignedOut_ReturnsUnauthorized()
        {
            await using var context = _database.CreateContext();

            var result = await CreateListsController(context, null)
                .CreateListAsync(new ContentListsApiController.ListRequest { Title = "清單" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task CreateListAsync_WithTitle_ReturnsCreatedWithListPage()
        {
            await using var context = _database.CreateContext();

            var result = await CreateListsController(context, OwnerId)
                .CreateListAsync(new ContentListsApiController.ListRequest { Title = "  想看的  " }, CancellationToken.None);

            var created = result as CreatedResult;
            Assert.That(created, Is.Not.Null, "應回傳 201");
            var list = await context.ContentLists.AsNoTracking().SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(created!.Location, Is.EqualTo($"/Lists/{list.ContentListId}"));
                Assert.That(list.Title, Is.EqualTo("想看的"));
                Assert.That(list.Visibility, Is.EqualTo(ContentListVisibility.Private));
            });
        }

        [Test]
        public async Task AddItemAsync_WhenOtherUsersPrivateList_ReturnsNotFound()
        {
            var listId = await CreateListAsync(ContentListVisibility.Private);
            await using var context = _database.CreateContext();

            var result = await CreateListsController(context, OtherId).AddItemAsync(listId, NovelItem(), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
        }

        [Test]
        public async Task AddItemAsync_WhenOtherUsersPublicList_ReturnsForbid()
        {
            var listId = await CreateListAsync(ContentListVisibility.Public);
            await using var context = _database.CreateContext();

            var result = await CreateListsController(context, OtherId).AddItemAsync(listId, NovelItem(), CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ForbidResult>());
            Assert.That(await context.ContentListItems.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task AddWatchLaterItemAsync_CalledTwice_CreatesOneWatchLaterWithOneItem()
        {
            await using (var context = _database.CreateContext())
            {
                await CreateListsController(context, OwnerId).AddWatchLaterItemAsync(NovelItem(), CancellationToken.None);
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateListsController(context, OwnerId).AddWatchLaterItemAsync(NovelItem(), CancellationToken.None);
                Assert.That(result, Is.InstanceOf<OkObjectResult>());
            }

            await using var check = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(check.ContentLists.Count(l => l.Kind == ContentListKind.WatchLater), Is.EqualTo(1));
                Assert.That(check.ContentListItems.Count(), Is.EqualTo(1));
            });
        }

        [Test]
        public async Task AddWatchLaterItemAsync_WhenAnnouncement_ReturnsNotFoundWithoutCreatingList()
        {
            await using var context = _database.CreateContext();
            var request = new ContentListsApiController.ItemRequest { ContentType = RecommendationContentType.Article, ContentId = AnnouncementId };

            var result = await CreateListsController(context, OwnerId).AddWatchLaterItemAsync(request, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
            Assert.That(await context.ContentLists.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task DeleteListAsync_WhenWatchLater_ReturnsBadRequest()
        {
            int watchLaterId;
            await using (var context = _database.CreateContext())
            {
                watchLaterId = await new ContentListService(context).GetOrCreateWatchLaterIdAsync(OwnerId);
            }

            await using var deleteContext = _database.CreateContext();
            var result = await CreateListsController(deleteContext, OwnerId).DeleteListAsync(watchLaterId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
        }

        [Test]
        public async Task RestoreListAsync_ByOwner_ReturnsOkAndOthersCannotRestore()
        {
            int listId;
            await using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                listId = (await service.CreateAsync(OwnerId, new ContentListInput { Title = "清單", Visibility = ContentListVisibility.Public })).Id!.Value;
                await service.DeleteAsync(OwnerId, listId);
            }

            await using (var context = _database.CreateContext())
            {
                var other = await CreateListsController(context, OtherId).RestoreListAsync(listId, CancellationToken.None);
                var signedOut = await CreateListsController(context, null).RestoreListAsync(listId, CancellationToken.None);
                Assert.That(other, Is.InstanceOf<NotFoundResult>());
                Assert.That(signedOut, Is.InstanceOf<UnauthorizedResult>());
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateListsController(context, OwnerId).RestoreListAsync(listId, CancellationToken.None);
                Assert.That(result, Is.InstanceOf<OkObjectResult>());
            }

            await using var check = _database.CreateContext();
            Assert.That(await check.ContentLists.AnyAsync(l => l.ContentListId == listId && !l.IsDeleted), Is.True);
        }

        [Test]
        public async Task LikeNovelAsync_WhenSignedOut_ReturnsUnauthorized()
        {
            await using var context = _database.CreateContext();

            var result = await CreateLikesController(context, null).LikeNovelAsync(NovelId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task LikeNovelAsync_CalledTwice_KeepsSingleLike()
        {
            await using (var context = _database.CreateContext())
            {
                await CreateLikesController(context, OwnerId).LikeNovelAsync(NovelId, CancellationToken.None);
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateLikesController(context, OwnerId).LikeNovelAsync(NovelId, CancellationToken.None);
                Assert.That(result, Is.InstanceOf<OkObjectResult>());
            }

            await using var check = _database.CreateContext();
            Assert.That(await check.ContentLikes.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task LikeArticleAsync_WhenAnnouncement_ReturnsNotFound()
        {
            await using var context = _database.CreateContext();

            var result = await CreateLikesController(context, OwnerId).LikeArticleAsync(AnnouncementId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
            Assert.That(await context.ContentLikes.CountAsync(), Is.Zero);
        }
    }
}
