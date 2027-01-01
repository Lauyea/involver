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
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Common;
using Involver.Pages.Novels;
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

using NUnit.Framework;

namespace InvolverTest.Pages.Novels
{
    /// <summary>
    /// 小說新增頁（/Novels/Create）的測試：作者一律是登入者，不讀表單送來的 ProfileID（Issue #292）
    /// </summary>
    [TestFixture]
    public class CreateModelTests
    {
        private const string AuthorId = "author";
        private const string VictimId = "victim";
        private const string Introduction = "這是一部測試用的小說介紹。";

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;
        private IAuthorizationService _authorizationService = null!;
        private IAchievementService _achievementService = null!;
        private ITagService _tagService = null!;
        private ICategoryService _categoryService = null!;
        private ISeriesService _seriesService = null!;
        private INovelMemberService _memberService = null!;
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

            _memberService = Substitute.For<INovelMemberService>();
            _memberService.HasPrivateSlotAsync(AuthorId, Arg.Any<CancellationToken>()).Returns(true);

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

        [Test]
        public async Task OnPostAsync_WithPrivateRoom_SavesVisibilityAndOpensMemberList()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, visibility: NovelVisibility.MembersOnly);

            var result = await page.OnPostAsync(CancellationToken.None);

            var redirect = result as RedirectToPageResult;
            Assert.That((redirect?.PageName, redirect?.Fragment), Is.EqualTo(("./Details", "members")));
            var novel = context.Novels.Single();
            Assert.That(novel.Visibility, Is.EqualTo(NovelVisibility.MembersOnly));
            Assert.That(novel.Block, Is.False);
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task OnPostAsync_WithPrivateRoomThatIsNotAllowed_ShowsErrorAndSavesNothing(bool hasSlot, bool primeRead)
        {
            _memberService.HasPrivateSlotAsync(AuthorId, Arg.Any<CancellationToken>()).Returns(hasSlot);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, visibility: NovelVisibility.MembersOnly);
            page.Novel.PrimeRead = primeRead;

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.ErrorMessage, Is.Not.Empty);
            Assert.That(context.Novels.Any(), Is.False);
        }

        [Test]
        public async Task OnPostAsync_WithOtherProfileIdInForm_SavesNovelUnderSignedInUser()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, VictimId);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var novel = await verifyContext.Novels.SingleAsync();
            Assert.That(novel.ProfileID, Is.EqualTo(AuthorId));
            Assert.That(novel.Title, Is.EqualTo("新小說"));
            await _achievementService.Received(1).EvaluateAsync(AuthorId, Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>());
            await _achievementService.DidNotReceive().EvaluateAsync(VictimId, Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_WithoutProfileIdInForm_SavesNovelUnderSignedInUser()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);
            // 表單沒有 ProfileID 時，模型繫結會留下必填的錯誤
            page.ModelState.AddModelError("Novel.ProfileID", "必填");

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var novel = await verifyContext.Novels.SingleAsync();
            Assert.That(novel.ProfileID, Is.EqualTo(AuthorId));
        }

        [Test]
        public async Task OnPostAsync_WhenOtherAuthorHasTagPrefixedSameTitle_ReturnsPageWithTitleError()
        {
            await SeedNovelAsync("[同人二創] 新小說", isDeleted: false);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.ModelState["Novel.Title"]?.Errors.Single().ErrorMessage, Does.Contain("[同人二創] 新小說"));
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Novels.CountAsync(), Is.EqualTo(1));
        }

        // 和小說頁的可見性一致：不公開的小說只有作者本人與小說的管理者看得到名稱
        [TestCase(VictimId, null, false)]
        [TestCase(VictimId, "ArticleManagers", false)]
        [TestCase(VictimId, "NovelManagers", true)]
        [TestCase(VictimId, "NovelAdministrators", true)]
        [TestCase(AuthorId, null, true)]
        public async Task OnPostAsync_WhenSameTitleNovelIsNotPublic_ShowsTitleOnlyToViewers(string ownerId, string? role, bool showsTitle)
        {
            await SeedNovelAsync("[標籤] 新小說", isDeleted: false, ownerId, block: true);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, role: role);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            var message = page.ModelState["Novel.Title"]?.Errors.Single().ErrorMessage;
            Assert.That(message, showsTitle ? Does.Contain("[標籤] 新小說") : Does.Not.Contain("[標籤]").And.Contain("已經有人使用"));
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Novels.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task OnPostAsync_WhenBothPublicAndNotPublicTitlesMatch_ShowsPublicTitle()
        {
            await SeedNovelAsync("[不公開] 新小說", isDeleted: false, block: true);
            await SeedNovelAsync("[公開] 新小說", isDeleted: false);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);

            await page.OnPostAsync(CancellationToken.None);

            var message = page.ModelState["Novel.Title"]?.Errors.Single().ErrorMessage;
            Assert.That(message, Does.Contain("[公開] 新小說").And.Not.Contain("[不公開]"));
        }

        [Test]
        public async Task OnPostAsync_WhenOnlyLongerTitleExists_SavesNovel()
        {
            await SeedNovelAsync("新小說 續篇", isDeleted: false);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Novels.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task OnPostAsync_WhenSameTitleNovelIsDeleted_SavesNovel()
        {
            await SeedNovelAsync("新小說", isDeleted: true);
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null);

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Novels.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task OnPostAsync_WhenTitleHasSurroundingSpaces_SavesTrimmedTitle()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, title: "  新小說　 ");

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var novel = await verifyContext.Novels.SingleAsync();
            Assert.That(novel.Title, Is.EqualTo("新小說"));
        }

        [Test]
        public async Task OnPostAsync_WhenTrimmedTitleIsTooShort_ReturnsPageWithTitleError()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, profileIdInForm: null, title: "  新  ");

            var result = await page.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.ModelState["Novel.Title"]?.Errors, Has.Count.EqualTo(1));
            using var verifyContext = _database.CreateContext();
            Assert.That(await verifyContext.Novels.CountAsync(), Is.Zero);
        }

        /// <summary>
        /// 先放一本小說
        /// </summary>
        /// <param name="title">小說名稱</param>
        /// <param name="isDeleted">是否已刪除</param>
        /// <param name="ownerId">作者</param>
        /// <param name="block">是否不公開（私人房間或被封鎖）</param>
        private async Task SeedNovelAsync(string title, bool isDeleted, string ownerId = VictimId, bool block = false)
        {
            using var context = _database.CreateContext();
            context.Novels.Add(new Novel { Title = title, Introduction = Introduction, ProfileID = ownerId, IsDeleted = isDeleted, Block = block });
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 建立以 <see cref="AuthorId"/> 登入、送出小說表單的頁面
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="profileIdInForm">表單送出的 Novel.ProfileID；null 為沒有送出</param>
        /// <param name="title">表單送出的小說名稱</param>
        /// <param name="role">登入者的角色；null 為一般作者</param>
        /// <returns>頁面</returns>
        private CreateModel CreatePage(ApplicationDbContext context, string? profileIdInForm, string title = "新小說", string? role = null, NovelVisibility visibility = NovelVisibility.Public)
        {
            var form = new Dictionary<string, StringValues>
            {
                ["Novel.Title"] = title,
                ["Novel.Introduction"] = Introduction,
                ["Novel.Visibility"] = visibility.ToString(),
                // 舊版的私人房間欄位；封鎖只能由管理者設定
                ["Novel.Block"] = "true",
            };
            if (profileIdInForm != null)
            {
                form["Novel.ProfileID"] = profileIdInForm;
            }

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

            return new CreateModel(context, _authorizationService, _userManager, _achievementService, _tagService, _categoryService, _seriesService, _memberService, NullLogger<CreateModel>.Instance)
            {
                PageContext = pageContext,
                // 模擬 [BindProperty] 綁定的結果
                Novel = new Novel { Title = title, Introduction = Introduction, ProfileID = profileIdInForm!, Visibility = visibility },
            };
        }
    }
}
