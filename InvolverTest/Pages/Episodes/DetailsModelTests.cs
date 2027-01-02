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
using DataAccess.Services;

using Involver.Common;
using Involver.Helpers;
using Involver.Models.ViewModels;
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
    /// 章節頁（/Episodes/Details）的測試：上一章／下一章要跳過已刪除的章節、複製 Markdown 的內容
    /// </summary>
    [TestFixture]
    public class DetailsModelTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;
        private UserManager<InvolverUser> _userManager = null!;
        private IAchievementService _achievementService = null!;
        private IEpisodeReadService _episodeReadService = null!;
        private RenderedContentCache _contentCache = null!;

        [SetUp]
        public void SetUp()
        {
            _contentCache = new RenderedContentCache();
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

            _episodeReadService = Substitute.For<IEpisodeReadService>();
            _achievementService = Substitute.For<IAchievementService>();
            _achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
            _contentCache.Dispose();
        }

        [Test]
        public async Task OnGetAsync_WhenAdjacentEpisodesAreDeleted_SkipsDeletedEpisodes()
        {
            SeedEpisodes((1, false), (2, true), (3, false), (4, true), (5, false));
            using var context = _database.CreateContext();
            var page = CreatePage(context);

            var result = await page.OnGetAsync(3, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.PreviousEpisode?.EpisodeId, Is.EqualTo(1));
            Assert.That(page.NextEpisode?.EpisodeId, Is.EqualTo(5));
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
            Assert.That(page.PreviousEpisode?.EpisodeId, Is.EqualTo(1));
            Assert.That(page.NextEpisode?.EpisodeId, Is.EqualTo(3));
        }

        [Test]
        public async Task OnGetAsync_WithDeletedAndScheduledEpisodes_CountsOnlyVisibleEpisodes()
        {
            SeedEpisodes((1, false), (2, true), (3, false), (4, false), (5, false));
            using (var setup = _database.CreateContext())
            {
                setup.Episodes.Single(e => e.EpisodeID == 5).PublishAt = DateTime.UtcNow.AddDays(1);
                setup.SaveChanges();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context);

            await page.OnGetAsync(3, null, CancellationToken.None);

            Assert.That((page.EpisodeNumber, page.EpisodeCount), Is.EqualTo((2, 3)));
            Assert.That(page.GetReaderNav("章節導覽").Next, Is.EqualTo(new ReaderNavViewModel.EpisodeLink(4, "第 4 章")));
        }

        [Test]
        public async Task OnGetAsync_WhenContentIsEdited_ReturnsNewSanitizedContent()
        {
            SeedEpisodes((1, false));
            var first = await GetContentAsync("<p>舊的內文</p><script>a()</script>");
            var second = await GetContentAsync("<p>新的內文</p>");

            Assert.That(first, Is.EqualTo("<p>舊的內文</p>"));
            Assert.That(second, Is.EqualTo("<p>新的內文</p>"));
        }

        [Test]
        public async Task OnGetAsync_WhenNovelIsBlockedAfterContentIsCached_ReturnsNotFound()
        {
            SeedEpisodes((1, false));
            await GetContentAsync("<p>內文</p>");
            using (var setup = _database.CreateContext())
            {
                setup.Novels.Single().Block = true;
                setup.SaveChanges();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context);
            var result = await page.OnGetAsync(1, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
            Assert.That(page.ProcessedContent, Is.Null);
        }

        /// <summary>
        /// 改寫第 1 章的內文，再以訪客打開，取得頁面要輸出的內文
        /// </summary>
        /// <param name="content">存進資料庫的內文</param>
        /// <returns>頁面輸出的 HTML</returns>
        private async Task<string?> GetContentAsync(string content)
        {
            using (var setup = _database.CreateContext())
            {
                setup.Episodes.Single(e => e.EpisodeID == 1).Content = content;
                setup.SaveChanges();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context);
            await page.OnGetAsync(1, null, CancellationToken.None);
            return page.ProcessedContent.ToString();
        }

        [TestCase(AuthorId, true)]
        [TestCase(ReaderId, false)]
        public async Task OnGetAsync_WhenEpisodeIsScheduled_OnlyNovelAuthorCanInteract(string userId, bool expected)
        {
            SeedEpisodes((1, false));
            SeedReader();
            using (var seed = _database.CreateContext())
            {
                // 管理員代替作者新增的章節，擁有者是管理員
                var episode = seed.Episodes.Single();
                episode.OwnerID = userId;
                episode.PublishAt = DateTime.UtcNow.AddDays(1);
                seed.SaveChanges();
            }

            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
            using var context = _database.CreateContext();
            var page = CreatePage(context);
            page.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Role, Involver.Authorization.Novel.Novels.NovelAdministratorsRole)], "test"));

            var result = await page.OnGetAsync(1, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.CanComment, Is.EqualTo(expected));
            Assert.That(page.CanCreateVoting, Is.EqualTo(expected));
        }

        /// <summary>
        /// 私人房間記作者與成員的閱讀進度；沒有加入的管理者進來查看不記（Issue #488）
        /// </summary>
        /// <param name="userId">觀看者</param>
        /// <param name="isMember">讀者是不是成員</param>
        /// <param name="expected">記不記閱讀進度</param>
        [TestCase(AuthorId, false, true)]
        [TestCase(ReaderId, true, true)]
        [TestCase(ReaderId, false, false)]
        public async Task OnGetAsync_InPrivateNovel_RecordsReadingOnlyForAuthorAndMembers(string userId, bool isMember, bool expected)
        {
            SeedEpisodes((1, false));
            SeedReader();
            using (var seed = _database.CreateContext())
            {
                seed.Novels.Single().Visibility = NovelVisibility.MembersOnly;
                if (isMember)
                {
                    seed.NovelMembers.Add(new NovelMember { NovelId = NovelId, ProfileId = ReaderId });
                }

                seed.SaveChanges();
            }

            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
            using var context = _database.CreateContext();
            var page = CreatePage(context);
            page.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Role, Involver.Authorization.Novel.Novels.NovelManagersRole)], "test"));

            var result = await page.OnGetAsync(1, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.TracksReading, Is.EqualTo(expected));
            await _episodeReadService.Received(expected ? 1 : 0).RecordOpenAsync(userId, 1, true, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnGetMarkdownAsync_WithDrawnAnka_ListsAnkaSeparatelyFromReplies()
        {
            SeedEpisodes((1, false));
            SeedReader();
            SeedComment(
                DateTime.Now.AddHours(-1),
                DateTime.Now,
                new Message { Content = "往北走", ProfileID = ReaderId, IsAnka = true, IsAnkaAdopted = true, IsAnkaDrawn = true },
                new Message { Content = "期待下一章", ProfileID = ReaderId });

            var markdown = await GetMarkdownAsync();

            var replies = markdown[markdown.IndexOf("#### 回覆", StringComparison.Ordinal)..];
            Assert.That(markdown, Does.Contain("#### 安價"));
            Assert.That(markdown, Does.Contain("- **#1 抽中** reader：往北走"));
            Assert.That(replies, Does.Contain("- reader：期待下一章"));
            Assert.That(replies, Does.Not.Contain("往北走"));
        }

        [Test]
        public async Task OnGetMarkdownAsync_WithBlockedReplyAndDeletedAccount_HidesContentAndKeepsReply()
        {
            SeedEpisodes((1, false));
            SeedReader();
            SeedComment(
                null,
                null,
                new Message { Content = "違規內容", ProfileID = ReaderId, Block = true },
                new Message { Content = "帳號刪除前的回覆", ProfileID = null });

            var markdown = await GetMarkdownAsync();

            Assert.That(markdown, Does.Contain("- reader：（已封鎖）"));
            Assert.That(markdown, Does.Not.Contain("違規內容"));
            Assert.That(markdown, Does.Contain("- 已刪除的帳號：帳號刪除前的回覆"));
            Assert.That(markdown, Does.Not.Contain("#### 安價"));
        }

        [Test]
        public async Task OnGetMarkdownAsync_WithEpisodeAndCommentVotings_PutsEachWhereItBelongs()
        {
            SeedEpisodes((1, false));
            SeedReader();
            SeedComment(null, null);
            using (var context = _database.CreateContext())
            {
                int commentId = context.Comments.Single().CommentID;
                context.Votings.Add(CreateVoting("章節的投票", commentId: null, deadLine: DateTime.Now.AddDays(1)));
                // 已經過了期限、排程還沒結束的投票，匯出時要顯示結果；撤銷的票不算
                var ended = CreateVoting("評論的投票", commentId, deadLine: DateTime.Now.AddMinutes(-1));
                ended.NormalOptions!.First().Votes = [new Vote { OwnerID = ReaderId, Value = 0 }, new Vote { OwnerID = AuthorId, Value = 0, RevokedAt = DateTime.UtcNow }];
                context.Votings.Add(ended);
                context.SaveChanges();
            }

            var markdown = await GetMarkdownAsync();

            int commentsIndex = markdown.IndexOf("## 評論與留言", StringComparison.Ordinal);
            var body = markdown[..commentsIndex];
            var comments = markdown[commentsIndex..];
            Assert.That(body, Does.Contain("## 投票"));
            Assert.That(body, Does.Contain("**章節的投票**"));
            Assert.That(body, Does.Contain("投票中，"));
            Assert.That(body, Does.Not.Contain("評論的投票"));
            Assert.That(comments, Does.Contain("#### 投票"));
            Assert.That(comments, Does.Contain("**評論的投票**"));
            Assert.That(comments, Does.Contain("- 往北走：1 票（100%），**被選中**"));
            Assert.That(comments.IndexOf("接下來往哪走？", StringComparison.Ordinal), Is.LessThan(comments.IndexOf("**評論的投票**", StringComparison.Ordinal)));
        }

        [Test]
        public async Task OnGetMarkdownAsync_WithoutVotings_HasNoVotingSection()
        {
            SeedEpisodes((1, false));
            SeedComment(null, null);

            Assert.That(await GetMarkdownAsync(), Does.Not.Contain("投票"));
        }

        [Test]
        public async Task OnGetAsync_WhenVotingCommentIsBlocked_HidesVotingAndBasedOnLink()
        {
            SeedEpisodes((1, false), (2, false));
            using (var context = _database.CreateContext())
            {
                var voting = CreateVoting("被封鎖的投票", commentId: null, deadLine: DateTime.Now.AddDays(1));
                voting.Comment = new Comment { Content = "違規內容", ProfileID = AuthorId, EpisodeID = 1, Block = true };
                context.Votings.Add(voting);
                context.Votings.Add(CreateVoting("章節的投票", commentId: null, deadLine: DateTime.Now.AddDays(2)));
                context.SaveChanges();
                context.Episodes.Single(e => e.EpisodeID == 2).BasedOnVotingID = voting.VotingID;
                context.SaveChanges();
            }

            using var query = _database.CreateContext();
            var votingPage = CreatePage(query);
            await votingPage.OnGetAsync(1, null, CancellationToken.None);
            var nextPage = CreatePage(query);
            await nextPage.OnGetAsync(2, null, CancellationToken.None);

            Assert.That(votingPage.Votings.Select(v => v.Title), Is.EqualTo(new[] { "章節的投票" }));
            Assert.That(votingPage.PageMeta.Description, Does.StartWith("投票進行中：章節的投票"));
            Assert.That(nextPage.BasedOnVoting, Is.Null);
        }

        /// <summary>
        /// 建立第 1 章的免費限時投票，有兩個選項
        /// </summary>
        /// <param name="title">標題</param>
        /// <param name="commentId">投票所在的評論；章節投票為 null</param>
        /// <param name="deadLine">期限</param>
        /// <returns>還沒存檔的投票</returns>
        private static Voting CreateVoting(string title, int? commentId, DateTime deadLine) => new()
        {
            Title = title,
            EpisodeID = 1,
            CommentID = commentId,
            OwnerID = AuthorId,
            Policy = PolicyType.Equality,
            Limit = LimitType.Time,
            DeadLine = deadLine,
            CreateTime = DateTime.Now,
            NormalOptions = [new NormalOption { Content = "往北走" }, new NormalOption { Content = "往南走" }],
        };

        [Test]
        public async Task OnGetMarkdownAsync_WhenNotAuthor_ReturnsForbid()
        {
            SeedEpisodes((1, false));
            _userManager.GetUserAsync(Arg.Any<ClaimsPrincipal>()).Returns(new InvolverUser { Id = ReaderId });
            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnGetMarkdownAsync(1, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ForbidResult>());
        }

        /// <summary>
        /// 以作者身分取得第 1 章的 Markdown
        /// </summary>
        /// <returns>Markdown 內容</returns>
        private async Task<string> GetMarkdownAsync()
        {
            _userManager.GetUserAsync(Arg.Any<ClaimsPrincipal>()).Returns(new InvolverUser { Id = AuthorId });
            using var context = _database.CreateContext();
            var result = await CreatePage(context).OnGetMarkdownAsync(1, CancellationToken.None);
            return ((ContentResult)result).Content!;
        }

        /// <summary>
        /// 建立一位讀者
        /// </summary>
        private void SeedReader()
        {
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = ReaderId, UserName = ReaderId });
            context.Profiles.Add(new Profile { ProfileID = ReaderId, UserName = ReaderId, SeqNo = 2 });
            context.SaveChanges();
        }

        /// <summary>
        /// 在第 1 章建立作者的評論與底下的回覆
        /// </summary>
        /// <param name="ankaDeadline">安價截止時間；沒有開放安價時為 null</param>
        /// <param name="ankaDrawnAt">安價抽選時間；還沒抽選時為 null</param>
        /// <param name="messages">回覆</param>
        private void SeedComment(DateTime? ankaDeadline, DateTime? ankaDrawnAt, params Message[] messages)
        {
            using var context = _database.CreateContext();
            context.Comments.Add(new Comment
            {
                Content = "<p>接下來往哪走？</p>",
                ProfileID = AuthorId,
                EpisodeID = 1,
                AnkaDeadline = ankaDeadline,
                AnkaDrawnAt = ankaDrawnAt,
                Messages = messages.ToList(),
            });
            context.SaveChanges();
        }

        [TestCase(false, false, false, true)]
        [TestCase(true, false, false, false)]
        [TestCase(false, true, false, false)]
        [TestCase(false, false, true, false)]
        public async Task OnGetAsync_ByAnonymousAndState_ShowsOnlyPublicEpisode(bool isNovelBlocked, bool isNovelDeleted, bool isEpisodeDeleted, bool found)
        {
            SeedEpisodes((1, isEpisodeDeleted));
            using (var setup = _database.CreateContext())
            {
                var novel = setup.Novels.Single();
                novel.Block = isNovelBlocked;
                novel.IsDeleted = isNovelDeleted;
                setup.SaveChanges();
            }

            using var context = _database.CreateContext();

            var result = await CreatePage(context).OnGetAsync(1, null, CancellationToken.None);

            Assert.That(result, Is.InstanceOf(found ? typeof(PageResult) : typeof(NotFoundResult)));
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
                _episodeReadService,
                Substitute.For<ISeriesService>(),
                new SideStoryService(context),
                Substitute.For<ICharacterRecruitmentService>(),
                Substitute.For<IResultCitationService>(),
                new AnkaService(context, TimeProvider.System),
                new VotingEndService(context, TimeZoneInfo.Local),
                _contentCache)
            {
                PageContext = new PageContext(actionContext),
                Url = urlHelper,
            };
        }
    }
}
