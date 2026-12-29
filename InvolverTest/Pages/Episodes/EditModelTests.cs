using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Pages.Episodes;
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

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Episodes
{
    /// <summary>
    /// 章節編輯頁（/Episodes/Edit）的測試：編輯不會改變章節的擁有者
    /// </summary>
    [TestFixture]
    public class EditModelTests
    {
        private const string AuthorId = "author";
        private const string AdminId = "admin";
        private const int NovelId = 1;
        private const int EpisodeId = 10;

        private SqliteTestDatabase _database = null!;
        private IAuthorizationService _authorizationService = null!;
        private IAchievementService _achievementService = null!;
        private ICharacterRecruitmentService _recruitmentService = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
                context.Users.Add(new InvolverUser { Id = AdminId, UserName = AdminId });
                context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
                context.Profiles.Add(new Profile { ProfileID = AdminId, UserName = AdminId, SeqNo = 2 });
                context.Novels.Add(new Novel { NovelID = NovelId, Title = "測試小說", Introduction = "介紹", ProfileID = AuthorId });
                context.Episodes.Add(new Episode
                {
                    EpisodeID = EpisodeId,
                    Title = "第一章",
                    Content = "原本的內容",
                    NovelID = NovelId,
                    OwnerID = AuthorId,
                    UpdateTime = DateTime.Now,
                });
                context.SaveChanges();
            }

            // 管理員與作者都通過小說的 Update 授權；這裡只測擁有者
            _authorizationService = Substitute.For<IAuthorizationService>();
            _authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Success());

            _achievementService = Substitute.For<IAchievementService>();
            _recruitmentService = Substitute.For<ICharacterRecruitmentService>();
            _recruitmentService
                .GetEpisodeCharacterOptionsAsync(Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
                .Returns([new EpisodeCharacterOption(5, "嚮導", "reader", NovelId, "測試小說", IsMarked: true)]);
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(AdminId)]
        [TestCase(AuthorId)]
        public async Task OnPostAsync_WhenEdited_KeepsOriginalOwner(string editorId)
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, editorId);

            var result = await page.OnPostAsync(EpisodeId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var verifyContext = _database.CreateContext();
            var episode = await verifyContext.Episodes
                .AsNoTracking()
                .SingleAsync(e => e.EpisodeID == EpisodeId);
            Assert.That(episode.OwnerID, Is.EqualTo(AuthorId));
            Assert.That(episode.Content, Is.EqualTo("改過的內容"));
        }

        [Test]
        public async Task OnPostAsync_WhenOwnerIsNullAndAdminEdits_SetsNovelAuthorAsOwner()
        {
            using (var setupContext = _database.CreateContext())
            {
                var original = await setupContext.Episodes.SingleAsync(e => e.EpisodeID == EpisodeId);
                original.OwnerID = null;
                await setupContext.SaveChangesAsync();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context, AdminId);

            await page.OnPostAsync(EpisodeId, CancellationToken.None);

            using var verifyContext = _database.CreateContext();
            var episode = await verifyContext.Episodes
                .AsNoTracking()
                .SingleAsync(e => e.EpisodeID == EpisodeId);
            Assert.That(episode.OwnerID, Is.EqualTo(AuthorId));
        }

        [Test]
        public async Task OnGetAsync_WithMarkedCharacter_SelectsIt()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, AuthorId);

            await page.OnGetAsync(EpisodeId, CancellationToken.None);

            Assert.That(page.Characters.SelectedIds, Is.EqualTo(new[] { 5 }));
            Assert.That(page.Characters.OriginalIds, Is.EqualTo(new[] { 5 }));
        }

        [Test]
        public async Task OnPostAsync_WithCharacters_UpdatesAppearances()
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, AuthorId);
            page.Characters.OriginalIds = [5];
            page.Characters.SelectedIds = [6];

            await page.OnPostAsync(EpisodeId, CancellationToken.None);

            await _recruitmentService.Received(1).UpdateEpisodeCharactersAsync(
                EpisodeId, page.Characters.OriginalIds, page.Characters.SelectedIds, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_WhenUnauthorizedWithInvalidForm_ForbidsWithoutLoadingCharacters()
        {
            _authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Failed());
            using var context = _database.CreateContext();
            var page = CreatePage(context, "other");
            page.ModelState.AddModelError("Episode.Title", "必填");

            var result = await page.OnPostAsync(EpisodeId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ForbidResult>());
            await _recruitmentService.DidNotReceiveWithAnyArgs().GetEpisodeCharacterOptionsAsync(default, default, default);
        }

        /// <summary>
        /// 建立以指定使用者送出章節編輯表單的頁面
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="editorId">編輯者的使用者 ID</param>
        /// <returns>頁面</returns>
        private EditModel CreatePage(ApplicationDbContext context, string editorId)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(editorId);

            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, editorId)], "Test")),
            };
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());

            return new EditModel(context, _authorizationService, userManager, _achievementService, new VotingEndService(context, TimeZoneInfo.Utc), _recruitmentService)
            {
                PageContext = new PageContext(actionContext),
                // 模擬 [BindProperty] 綁定的結果
                Episode = new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "改過的內容", NovelID = NovelId },
            };
        }
    }
}
