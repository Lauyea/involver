using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Common;
using Involver.Pages.Episodes;
using Involver.Services;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Episodes
{
    /// <summary>
    /// 章節頁（/Episodes/Details）的測試：上一章／下一章要跳過已刪除的章節
    /// </summary>
    [TestFixture]
    public class DetailsModelTests
    {
        private const string AuthorId = "author";
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;
        private IAchievementService _achievementService = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
                context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
                context.Novels.Add(new Novel { NovelID = NovelId, Title = "測試小說", Introduction = "介紹", ProfileID = AuthorId });
                context.SaveChanges();
            }

            // 以未登入的訪客瀏覽，不觸發任務與閱讀紀錄
            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns((string?)null);

            _achievementService = Substitute.For<IAchievementService>();
            _achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OnGetAsync_WhenAdjacentEpisodesAreDeleted_SkipsDeletedEpisodes()
        {
            SeedEpisodes((1, false), (2, true), (3, false), (4, true), (5, false));
            using var context = _database.CreateContext();
            var page = CreatePage(context);

            var result = await page.OnGetAsync(3, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.PreviousEpisode?.EpisodeID, Is.EqualTo(1));
            Assert.That(page.NextEpisode?.EpisodeID, Is.EqualTo(5));
        }

        [Test]
        public async Task OnGetAsync_WhenOnlyDeletedEpisodesAreAdjacent_ReturnsNoPreviousOrNext()
        {
            SeedEpisodes((1, true), (2, false), (3, true));
            using var context = _database.CreateContext();
            var page = CreatePage(context);

            var result = await page.OnGetAsync(2, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.PreviousEpisode, Is.Null);
            Assert.That(page.NextEpisode, Is.Null);
        }

        [Test]
        public async Task OnGetAsync_WhenAdjacentEpisodesAreNotDeleted_ReturnsNeighbours()
        {
            SeedEpisodes((1, false), (2, false), (3, false));
            using var context = _database.CreateContext();
            var page = CreatePage(context);

            var result = await page.OnGetAsync(2, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.PreviousEpisode?.EpisodeID, Is.EqualTo(1));
            Assert.That(page.NextEpisode?.EpisodeID, Is.EqualTo(3));
        }

        /// <summary>
        /// 在測試小說底下建立章節
        /// </summary>
        /// <param name="episodes">章節編號與是否已刪除</param>
        private void SeedEpisodes(params (int Id, bool IsDeleted)[] episodes)
        {
            using var context = _database.CreateContext();
            foreach (var (id, isDeleted) in episodes)
            {
                context.Episodes.Add(new Episode
                {
                    EpisodeID = id,
                    Title = $"第 {id} 章",
                    Content = "內容",
                    NovelID = NovelId,
                    OwnerID = AuthorId,
                    IsDeleted = isDeleted,
                });
            }

            context.SaveChanges();
        }

        /// <summary>
        /// 建立未登入訪客瀏覽的章節頁
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>頁面</returns>
        private DetailsModel CreatePage(ApplicationDbContext context)
        {
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());

            // 標題下方的按鈕列用 Url.Page 產生連結，相對路徑（./Edit）要知道目前的頁面
            actionContext.RouteData.Values["page"] = "/Episodes/Details";
            var urlHelper = Substitute.For<IUrlHelper>();
            urlHelper.ActionContext.Returns(actionContext);

            // 訪客不能編輯小說，所以看不到排定中的章節（Issue #270）
            var authorizationService = Substitute.For<IAuthorizationService>();
            authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Failed());

            return new DetailsModel(
                context,
                authorizationService,
                _userManager,
                _achievementService,
                Substitute.For<IMissionService>(),
                Substitute.For<IEpisodeReadService>(),
                Substitute.For<ISeriesService>(),
                new SideStoryService(context),
                Substitute.For<ICharacterRecruitmentService>(),
                Substitute.For<IResultCitationService>(),
                new VotingEndService(context, TimeZoneInfo.Local))
            {
                PageContext = new PageContext(actionContext),
                Url = urlHelper,
            };
        }
    }
}
