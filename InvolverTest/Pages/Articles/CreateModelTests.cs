using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.Recommendation;

using Involver.Common;
using Involver.Pages.Articles;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using NUnit.Framework;

namespace InvolverTest.Pages.Articles
{
    /// <summary>
    /// 文章新增頁（/Articles/Create）的測試：表單沒有 ProfileID 也能發表，作者一律是登入者
    /// </summary>
    [TestFixture]
    public class CreateModelTests
    {
        private const string AuthorId = "author";
        private const string VictimId = "victim";
        private const string ArticleTitle = "新文章";
        private const string ArticleContent = "<p>測試文章的內容。</p>";

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;
        private IAuthorizationService _authorizationService = null!;
        private IAchievementService _achievementService = null!;
        private ITagService _tagService = null!;
        private ICategoryService _categoryService = null!;
        private ISeriesService _seriesService = null!;
        private ServiceProvider _services = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
                context.Users.Add(new InvolverUser { Id = VictimId, UserName = VictimId });
                context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
                context.Profiles.Add(new Profile { ProfileID = VictimId, UserName = VictimId, SeqNo = 2 });
                context.SaveChanges();
            }

            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(AuthorId);

            _authorizationService = Substitute.For<IAuthorizationService>();
            _authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Success());

            _achievementService = Substitute.For<IAchievementService>();
            _achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());

            _tagService = Substitute.For<ITagService>();
            _tagService
                .ResolveTagsAsync(Arg.Any<string>(), Arg.Any<TagTarget>(), Arg.Any<string>(), Arg.Any<TagAuthorLevel>(), Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
                .Returns(new TagResolveResult());

            _categoryService = Substitute.For<ICategoryService>();
            _categoryService
                .SelectAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<IEnumerable<Tag>>(), Arg.Any<TagTarget>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(new CategorySelectionResult());

            _seriesService = Substitute.For<ISeriesService>();
            _seriesService
                .ResolveAsync(Arg.Any<RecommendationContentType>(), Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<SeriesFieldsInput>(), Arg.Any<CancellationToken>())
                .Returns(new SeriesAssignmentResult());

            // TryValidateModel 與 TryUpdateModelAsync 需要 MVC 的模型繫結與驗證服務
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddRazorPages();
            _services = services.BuildServiceProvider();
        }

        [TearDown]
        public void TearDown()
        {
            _services.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task OnPostAsync_WithoutProfileIdInForm_SavesArticleUnderSignedInUser()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);
            // 前提：頁面的表單沒有 ProfileID，綁定後的驗證會留下必填的錯誤
            Assert.That(page.ModelState["Article.ProfileID"]?.Errors, Has.Count.EqualTo(1));

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var article = await verifyContext.Articles.SingleAsync();
            Assert.That(article.ProfileID, Is.EqualTo(AuthorId));
            Assert.That(article.Title, Is.EqualTo(ArticleTitle));
            Assert.That(article.Content, Is.EqualTo(ArticleContent));
        }

        [Test]
        public async Task OnPostAsync_WithOtherProfileIdInForm_SavesArticleUnderSignedInUser()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, VictimId);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var article = await verifyContext.Articles.SingleAsync();
            Assert.That(article.ProfileID, Is.EqualTo(AuthorId));
            await _achievementService.Received(1).EvaluateAsync(AuthorId, Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>());
            await _achievementService.DidNotReceive().EvaluateAsync(VictimId, Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_WhenFollowUpWorkFails_StillRedirects()
        {
            _tagService.PromotePendingTagsAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("標籤失敗"));
            _achievementService.EvaluateAsync(default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("成就失敗"));
            using var context = _database.CreateContext();

            var result = await CreatePage(context, profileIdInForm: null).OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>(), "文章已經存檔，回報失敗會讓作者重送");
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Articles.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task OnPostAsync_WithoutTitle_ReturnsPageWithoutSaving()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, title: null);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.ModelState["Article.Title"]?.Errors, Has.Count.EqualTo(1));
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Articles.CountAsync(), Is.Zero);
        }

        /// <summary>
        /// 建立以 <see cref="AuthorId"/> 登入、送出文章表單的頁面，並和實際請求一樣先驗證綁定的文章
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="profileIdInForm">表單送出的 Article.ProfileID；null 為沒有送出</param>
        /// <param name="title">表單送出的標題；null 為沒有送出</param>
        /// <returns>頁面</returns>
        private CreateModel CreatePage(ApplicationDbContext context, string? profileIdInForm, string? title = ArticleTitle)
        {
            var form = new Dictionary<string, StringValues> { ["Article.Content"] = ArticleContent };
            if (title != null)
            {
                form["Article.Title"] = title;
            }

            if (profileIdInForm != null)
            {
                form["Article.ProfileID"] = profileIdInForm;
            }

            var httpContext = new DefaultHttpContext
            {
                RequestServices = _services,
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, AuthorId)], "Test")),
            };
            httpContext.Request.Method = "POST";
            httpContext.Request.ContentType = "application/x-www-form-urlencoded";
            httpContext.Request.Form = new FormCollection(form);

            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
            var page = new CreateModel(context, _authorizationService, _userManager, _achievementService, _tagService, _categoryService, _seriesService, NullLogger<CreateModel>.Instance)
            {
                PageContext = new PageContext(actionContext)
                {
                    ValueProviderFactories = [new FormValueProviderFactory()],
                },
                // 模擬 [BindProperty] 綁定的結果
                Article = new Article { Title = title!, Content = ArticleContent, ProfileID = profileIdInForm! },
            };
            page.TryValidateModel(page.Article, nameof(CreateModel.Article));

            return page;
        }
    }
}
