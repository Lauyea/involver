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
using Microsoft.Extensions.Primitives;

using NSubstitute;

using NUnit.Framework;

using ArticleRoles = Involver.Authorization.Article.Articles;

namespace InvolverTest.Pages.Articles
{
    /// <summary>
    /// 文章編輯頁（/Articles/Edit）的測試：封鎖只有文章管理者、管理員能改，作者送出的 Block 不生效
    /// </summary>
    [TestFixture]
    public class EditModelTests
    {
        private const string AuthorId = "author";
        private const string ArticleTitle = "測試文章";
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
                context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
                context.SaveChanges();
            }

            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(AuthorId);

            // 作者本人與管理者都通過 Update 授權；這裡只測封鎖欄位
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

            // TryUpdateModelAsync 需要 MVC 的模型繫結與驗證服務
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

        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task OnPostAsync_WhenAuthorPostsBlockChange_KeepsOriginalBlock(bool originalBlock, bool postedBlock)
        {
            var articleId = await SeedArticleAsync(originalBlock);
            using var context = _database.CreateContext();
            var page = CreatePage(context, postedBlock, role: null);

            var result = await page.OnPostAsync(articleId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            var article = await LoadArticleAsync(articleId);
            Assert.That(article.Block, Is.EqualTo(originalBlock));
            // 其他欄位照常更新
            Assert.That(article.Title, Is.EqualTo("改過的標題"));
        }

        // 授權服務是 mock：這裡只測 CanBlock 決定的欄位綁定。實際上 ArticleManagers 沒有 Update 授權，進不了編輯頁
        [TestCase("ArticleManagers", false, true)]
        [TestCase("ArticleManagers", true, false)]
        [TestCase("ArticleAdministrators", false, true)]
        [TestCase("ArticleAdministrators", true, false)]
        public async Task OnPostAsync_WhenManagerPostsBlockChange_UpdatesBlock(string role, bool originalBlock, bool postedBlock)
        {
            Assert.That(role, Is.EqualTo(ArticleRoles.ArticleManagersRole).Or.EqualTo(ArticleRoles.ArticleAdministratorsRole));
            var articleId = await SeedArticleAsync(originalBlock);
            using var context = _database.CreateContext();
            var page = CreatePage(context, postedBlock, role);

            var result = await page.OnPostAsync(articleId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            var article = await LoadArticleAsync(articleId);
            Assert.That(article.Block, Is.EqualTo(postedBlock));
        }

        /// <summary>
        /// 新增一篇 <see cref="AuthorId"/> 的一般文章
        /// </summary>
        /// <param name="block">文章是否已被封鎖</param>
        /// <returns>文章 ID</returns>
        private async Task<int> SeedArticleAsync(bool block)
        {
            using var context = _database.CreateContext();
            var article = new Article
            {
                Title = ArticleTitle,
                Content = ArticleContent,
                ProfileID = AuthorId,
                Type = ArticleType.General,
                Block = block,
                CreateTime = DateTime.Now,
                UpdateTime = DateTime.Now,
            };
            context.Articles.Add(article);
            await context.SaveChangesAsync();
            return article.ArticleID;
        }

        /// <summary>
        /// 從新的 DbContext 讀回文章，確認寫進資料庫的值
        /// </summary>
        /// <param name="articleId">文章 ID</param>
        /// <returns>文章</returns>
        private async Task<Article> LoadArticleAsync(int articleId)
        {
            using var context = _database.CreateContext();
            return await context.Articles
                .AsNoTracking()
                .SingleAsync(a => a.ArticleID == articleId);
        }

        /// <summary>
        /// 建立送出文章編輯表單的頁面
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="postedBlock">表單送出的 article.Block</param>
        /// <param name="role">登入者的角色；null 為一般作者</param>
        /// <returns>頁面</returns>
        private EditModel CreatePage(ApplicationDbContext context, bool postedBlock, string? role)
        {
            var form = new Dictionary<string, StringValues>
            {
                ["article.Title"] = "改過的標題",
                ["article.Content"] = ArticleContent,
                ["article.Block"] = postedBlock ? "true" : "false",
            };

            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, AuthorId) };
            if (role != null)
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            var httpContext = new DefaultHttpContext
            {
                RequestServices = _services,
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            };
            httpContext.Request.Method = "POST";
            httpContext.Request.ContentType = "application/x-www-form-urlencoded";
            httpContext.Request.Form = new FormCollection(form);

            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
            var pageContext = new PageContext(actionContext)
            {
                ValueProviderFactories = [new FormValueProviderFactory()],
            };

            return new EditModel(context, _authorizationService, _userManager, _achievementService, _tagService, _categoryService, _seriesService)
            {
                PageContext = pageContext,
                // 模擬 [BindProperty] 綁定的結果
                Article = new Article { Title = "改過的標題", Content = ArticleContent, ProfileID = AuthorId, Block = postedBlock },
            };
        }
    }
}
