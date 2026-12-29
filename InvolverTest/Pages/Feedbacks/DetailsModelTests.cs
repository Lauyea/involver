using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;

using Involver.Common;
using Involver.Pages.Feedbacks;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Feedbacks
{
    /// <summary>
    /// 意見回饋頁（/Feedbacks/Details）的採納：只能採納別人發的意見回饋
    /// </summary>
    [TestFixture]
    public class DetailsModelTests
    {
        private const string ManagerId = "manager";
        private const string ReporterId = "reporter";
        private const string AcceptLabel = "採納意見";

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;
        private IAuthorizationService _authorizationService = null!;
        private IAchievementService _achievementService = null!;
        private INotificationSetter _notificationSetter = null!;
        private ICoinService _coinService = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = ManagerId, UserName = ManagerId });
                context.Users.Add(new InvolverUser { Id = ReporterId, UserName = ReporterId });
                context.Profiles.Add(new Profile { ProfileID = ManagerId, UserName = ManagerId, SeqNo = 1 });
                context.Profiles.Add(new Profile { ProfileID = ReporterId, UserName = ReporterId, SeqNo = 2 });
                context.SaveChanges();
            }

            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(ManagerId);

            // 登入者是文章的管理者，通過授權；這裡只測採納的條件
            _authorizationService = Substitute.For<IAuthorizationService>();
            _authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Success());

            _achievementService = Substitute.For<IAchievementService>();
            _achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());
            _notificationSetter = Substitute.For<INotificationSetter>();
            _coinService = Substitute.For<ICoinService>();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OnPostAcceptAsync_WithFeedbackFromOtherUser_AcceptsAndRewardsReporter()
        {
            var id = await SeedArticleAsync(ReporterId, ArticleType.Feedback);
            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnPostAcceptAsync(id, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            Assert.That(await LoadAcceptAsync(id), Is.True);
            await _coinService.ReceivedWithAnyArgs(1).AddVirtualCoinsAsync(default!, default, default!, default);
            await _coinService.Received(1).AddVirtualCoinsAsync(ReporterId, 50, Arg.Any<CoinTransactionInfo>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAcceptAsync_WithOwnFeedback_ReturnsForbidWithoutReward()
        {
            var id = await SeedArticleAsync(ManagerId, ArticleType.Feedback);
            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnPostAcceptAsync(id, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ForbidResult>());
            await AssertNotAcceptedAsync(id);
        }

        [TestCase(ArticleType.General)]
        [TestCase(ArticleType.Announcement)]
        public async Task OnPostAcceptAsync_WithOtherArticleType_ReturnsNotFoundWithoutReward(ArticleType type)
        {
            var id = await SeedArticleAsync(ReporterId, type);
            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnPostAcceptAsync(id, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
            await AssertNotAcceptedAsync(id);
        }

        [TestCase(ReporterId, ArticleType.Feedback, true)]
        [TestCase(ManagerId, ArticleType.Feedback, false)]
        public async Task OnGetAsync_AsManager_ShowsAcceptOnlyWhenAcceptable(string ownerId, ArticleType type, bool expected)
        {
            var id = await SeedArticleAsync(ownerId, type);
            using var context = _database.CreateContext();
            var page = CreatePage(context);

            var result = await page.OnGetAsync(id, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.Toolbar.MenuItems.Any(i => i.Label == AcceptLabel), Is.EqualTo(expected));
        }

        [TestCase(ArticleType.General)]
        [TestCase(ArticleType.Announcement)]
        public async Task OnGetAsync_WithOtherArticleType_ReturnsNotFound(ArticleType type)
        {
            var id = await SeedArticleAsync(ReporterId, type);
            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnGetAsync(id, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
        }

        /// <summary>
        /// 確認沒有標成已採納，也沒有發放 In 幣
        /// </summary>
        /// <param name="articleId">ArticleID</param>
        private async Task AssertNotAcceptedAsync(int articleId)
        {
            Assert.That(await LoadAcceptAsync(articleId), Is.Null);
            await _coinService.DidNotReceiveWithAnyArgs().AddVirtualCoinsAsync(default!, default, default!, default);
        }

        /// <summary>
        /// 從新的 DbContext 讀回採納狀態
        /// </summary>
        /// <param name="articleId">ArticleID</param>
        /// <returns>採納狀態</returns>
        private async Task<bool?> LoadAcceptAsync(int articleId)
        {
            using var context = _database.CreateContext();
            return await context.Articles
                .Where(a => a.ArticleID == articleId)
                .Select(a => a.Accept)
                .SingleAsync();
        }

        /// <summary>
        /// 新增一筆還沒採納的資料
        /// </summary>
        /// <param name="ownerId">作者</param>
        /// <param name="type">類型</param>
        /// <returns>ArticleID</returns>
        private async Task<int> SeedArticleAsync(string ownerId, ArticleType type)
        {
            using var context = _database.CreateContext();
            var article = new Article
            {
                Title = "測試標題",
                Content = "<p>測試內容。</p>",
                ProfileID = ownerId,
                Type = type,
                CreateTime = DateTime.Now,
                UpdateTime = DateTime.Now,
            };
            context.Articles.Add(article);
            await context.SaveChangesAsync();
            return article.ArticleID;
        }

        /// <summary>
        /// 建立以 <see cref="ManagerId"/> 登入的頁面
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>頁面</returns>
        private DetailsModel CreatePage(ApplicationDbContext context)
        {
            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, ManagerId)], "Test")),
            };
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
            // Url.Page 的相對路徑（./Edit）從目前頁面的路由值解析
            actionContext.RouteData.Values["page"] = "/Feedbacks/Details";
            actionContext.ActionDescriptor.RouteValues["page"] = "/Feedbacks/Details";
            var url = Substitute.For<IUrlHelper>();
            url.ActionContext.Returns(actionContext);

            return new DetailsModel(context, _authorizationService, _userManager, _notificationSetter, _achievementService, _coinService)
            {
                PageContext = new PageContext(actionContext),
                Url = url,
            };
        }
    }
}
