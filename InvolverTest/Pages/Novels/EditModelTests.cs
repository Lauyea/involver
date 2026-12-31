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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Novels
{
    /// <summary>
    /// 編輯作品的可見度（Issue #396）：只有作者能改、進行中私人房間的上限、改成公開時通知成員
    /// </summary>
    [TestFixture]
    public class EditModelTests
    {
        private const string AuthorId = "author";
        private const string AdminId = "admin";
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;
        private ServiceProvider _services = null!;
        private INovelMemberService _memberService = null!;
        private INotificationSetter _notifications = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _memberService = Substitute.For<INovelMemberService>();
            _notifications = Substitute.For<INotificationSetter>();
            await using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = NovelId, Title = "作品", Introduction = "介紹介紹介紹介紹", ProfileID = AuthorId });
            await context.SaveChangesAsync();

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

        [TestCase(AuthorId, NovelVisibility.MembersOnly)]
        [TestCase(AdminId, NovelVisibility.Public)]
        public async Task OnPostAsync_ChangingVisibility_OnlyAppliesToAuthor(string userId, NovelVisibility expected)
        {
            _memberService.HasPrivateSlotAsync(AuthorId, Arg.Any<CancellationToken>()).Returns(true);

            await PostAsync(userId, NovelVisibility.MembersOnly);

            Assert.That(await GetVisibilityAsync(), Is.EqualTo(expected));
        }

        [TestCase(NovelVisibility.Public, false)]
        [TestCase(NovelVisibility.MembersOnly, true)]
        public async Task OnPostAsync_WhenNoPrivateSlotLeft_CannotStartOrReopenPrivateRoom(NovelVisibility visibility, bool end)
        {
            await SetNovelAsync(visibility, end);

            var page = await PostAsync(AuthorId, NovelVisibility.MembersOnly);

            Assert.That(page.ErrorMessage, Is.EqualTo(NovelAccessMessages.TooManyPrivateNovels));
            await using var context = _database.CreateContext();
            var novel = await context.Novels.SingleAsync();
            Assert.That((novel.Visibility, novel.End), Is.EqualTo((visibility, end)));
        }

        [Test]
        public async Task OnPostAsync_WhenAlreadyActivePrivateRoom_SavesWithoutNewSlot()
        {
            await SetNovelAsync(NovelVisibility.MembersOnly, end: false);

            var page = await PostAsync(AuthorId, NovelVisibility.MembersOnly);

            Assert.That(page.ErrorMessage, Is.Null);
            await _notifications.DidNotReceive().ForNovelOpenedAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_FromPrivateToPublic_NotifiesMembers()
        {
            await SetNovelAsync(NovelVisibility.MembersOnly, end: false);

            await PostAsync(AuthorId, NovelVisibility.Public);

            Assert.That(await GetVisibilityAsync(), Is.EqualTo(NovelVisibility.Public));
            await _notifications.Received(1).ForNovelOpenedAsync(NovelId, Arg.Any<CancellationToken>());
        }

        /// <summary>
        /// 設定作品目前的狀態
        /// </summary>
        /// <param name="visibility">誰能看</param>
        /// <param name="end">是否完結</param>
        private async Task SetNovelAsync(NovelVisibility visibility, bool end)
        {
            await using var context = _database.CreateContext();
            await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, visibility).SetProperty(n => n.End, end));
        }

        /// <summary>
        /// 讀取存檔後的可見度
        /// </summary>
        /// <returns>誰能看</returns>
        private async Task<NovelVisibility> GetVisibilityAsync()
        {
            await using var context = _database.CreateContext();
            return await context.Novels.Select(n => n.Visibility).SingleAsync();
        }

        /// <summary>
        /// 送出編輯表單，不勾選完結
        /// </summary>
        /// <param name="userId">登入者</param>
        /// <param name="visibility">表單送出的誰能看</param>
        /// <returns>處理後的頁面</returns>
        private async Task<EditModel> PostAsync(string userId, NovelVisibility visibility)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
            var authorizationService = Substitute.For<IAuthorizationService>();
            authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Success());
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());
            var tagService = Substitute.For<ITagService>();
            tagService
                .ResolveTagsAsync(Arg.Any<string>(), Arg.Any<TagTarget>(), Arg.Any<string>(), Arg.Any<TagAuthorLevel>(), Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
                .Returns(new TagResolveResult());
            var categoryService = Substitute.For<ICategoryService>();
            categoryService
                .SelectAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<IEnumerable<Tag>>(), Arg.Any<TagTarget>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(new CategorySelectionResult());
            var seriesService = Substitute.For<ISeriesService>();
            seriesService
                .ResolveAsync(Arg.Any<RecommendationContentType>(), Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<SeriesFieldsInput>(), Arg.Any<CancellationToken>())
                .Returns(new SeriesAssignmentResult());

            var httpContext = new DefaultHttpContext
            {
                RequestServices = _services,
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test")),
            };
            httpContext.Request.Method = "POST";
            httpContext.Request.ContentType = "application/x-www-form-urlencoded";
            httpContext.Request.Form = new FormCollection(new Dictionary<string, StringValues>
            {
                ["Novel.Introduction"] = "介紹介紹介紹介紹",
                ["Novel.End"] = "false",
                ["Novel.Visibility"] = visibility.ToString(),
            });

            await using var context = _database.CreateContext();
            var page = new EditModel(
                context, authorizationService, userManager, achievementService, tagService, categoryService, seriesService, _memberService, _notifications)
            {
                PageContext = new PageContext(new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary()))
                {
                    ValueProviderFactories = [new FormValueProviderFactory()],
                },
                Novel = new Novel { NovelID = NovelId, Title = "作品", Introduction = "介紹介紹介紹介紹", ProfileID = AuthorId, Visibility = visibility },
            };
            await page.OnPostAsync(NovelId, CancellationToken.None);
            return page;
        }
    }
}
