using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;

using Involver.Common;
using Involver.Controllers;
using Involver.Models.ViewModels.Api;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// CommentsApiController 的系統骰測試（Issue #301）：建立與編輯留言時移除偽造的擲骰標記、章節留言的介面擲骰
    /// </summary>
    [TestFixture]
    public class CommentsApiControllerTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const int EpisodeId = 1;
        private const string ForgedMarker = "<p class=\"dice-roll-info\">🎲 此評論有擲骰 3 次</p>";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId, Email = "author@example.test" });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "測試創作", Introduction = "介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task UpdateComment_WithForgedDiceMarker_RemovesIt()
        {
            int commentId = await AddCommentAsync("<p>原本的留言</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" + ForgedMarker }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            var content = (await check.Comments.SingleAsync(c => c.CommentID == commentId)).Content;
            Assert.That(content, Does.Contain("改過了"));
            Assert.That(content, Does.Not.Contain("dice-roll-info"));
        }

        [Test]
        public async Task UpdateComment_WhenCommentHasDice_ReturnsBadRequestAndKeepsContent()
        {
            const string original = "<p>2D10: 7</p><p class=\"dice-roll-info\" data-dicecount=\"1\">🎲 此評論有擲骰 1 次</p>";
            int commentId = await AddCommentAsync(original, withTextDice: true);
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>2D10: 20</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            var content = (await check.Comments.SingleAsync(c => c.CommentID == commentId)).Content;
            Assert.That(content, Is.EqualTo(original));
        }

        [Test]
        public async Task CreateComment_WithForgedMarkerAndTextDice_KeepsOnlyServerMarker()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto
            {
                Content = "<p>攻擊 Dice05D06</p><div class=\"note Dice-Roll-Info\">🎲 此評論有擲骰 9 次</div>",
                From = "episodes",
                FromID = EpisodeId
            };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<CreatedAtActionResult>());
            await using var check = _database.CreateContext();
            var content = (await check.Comments.SingleAsync()).Content;
            Assert.That(content, Does.Not.Contain("9 次"));
            Assert.That(content, Does.Contain("此評論擲了 5 顆骰子"));
        }

        [Test]
        public async Task CreateComment_WithTextDice_SavesDiceRolledCountWithoutPlaceholderDice()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto { Content = "<p>攻擊 Dice05D06，防禦 Dice02D10</p>", From = "episodes", FromID = EpisodeId };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            await using var check = _database.CreateContext();
            var comment = await check.Comments.Include(c => c.Dices).SingleAsync();
            Assert.That(comment.DiceRolledCount, Is.EqualTo(7));
            Assert.That(comment.Dices, Is.Empty);
            Assert.That(await check.Dices.CountAsync(), Is.Zero);
            var created = GetCreatedComment(result);
            Assert.That(created.HasRolledDice, Is.True);
        }

        [Test]
        public async Task CreateComment_WithoutDice_LeavesDiceRolledCountZero()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto { Content = "<p>單純留言</p>", From = "episodes", FromID = EpisodeId };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).DiceRolledCount, Is.Zero);
            var created = GetCreatedComment(result);
            Assert.That(created.HasRolledDice, Is.False);
        }

        [Test]
        public async Task CreateComment_WithPlainTextAtLimit_SavesWholeContent()
        {
            // & 跳脫後最長（&amp;），是純文字轉成 HTML 後最長的情況
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto { Content = new string('&', Parameters.CommentLength), IsPlainText = true, From = "episodes", FromID = EpisodeId };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<CreatedAtActionResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).Content, Has.Length.EqualTo((Parameters.CommentLength * 5) + "<p></p>".Length));
        }

        [Test]
        public async Task CreateComment_WhenSanitizedContentOverLimit_ReturnsBadRequestAndSavesNothing()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto { Content = CreateContentLongerAfterSanitizing(), From = "episodes", FromID = EpisodeId };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(), Is.False);
        }

        [Test]
        public async Task UpdateComment_WhenSanitizedContentOverLimit_ReturnsBadRequestAndKeepsContent()
        {
            const string original = "<p>原本的留言</p>";
            int commentId = await AddCommentAsync(original, withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = CreateContentLongerAfterSanitizing() }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync(c => c.CommentID == commentId)).Content, Is.EqualTo(original));
        }

        [TestCase(nameof(CommentsApiController.CreateCommentAsync))]
        [TestCase(nameof(CommentsApiController.UpdateCommentAsync))]
        public void RequestSizeLimit_OnContentActions_AllowsContentAtLimit(string actionName)
        {
            var limit = typeof(CommentsApiController).GetMethod(actionName)!.GetCustomAttribute<RequestSizeLimitAttribute>() as IRequestSizeLimitMetadata;

            // 中文的 UTF-8 是 3 個位元組
            Assert.That(limit?.MaxRequestBodySize, Is.GreaterThan(Parameters.CommentHtmlLength * 3));
        }

        [Test]
        public async Task GetComments_WithLegacyPlaceholderDice_ReturnsLockedCommentWithoutPlaceholder()
        {
            const string marker = "<p class=\"dice-roll-info\" data-dicecount=\"1\">🎲 此評論有擲骰 1 次</p>";
            await using (var setup = _database.CreateContext())
            {
                // 改版前的指令骰留言：一顆空骰，回填後 DiceRolledCount 是 1
                setup.Comments.Add(new Comment
                {
                    Content = "<p>2D10: 7</p>" + marker,
                    ProfileID = AuthorId,
                    EpisodeID = EpisodeId,
                    UpdateTime = System.DateTime.Now,
                    DiceRolledCount = 1,
                    Dices = [new Dice { Sides = 0, Value = 0 }]
                });
                setup.Comments.Add(new Comment { Content = "<p>沒擲骰</p>" + marker, ProfileID = AuthorId, EpisodeID = EpisodeId, UpdateTime = System.DateTime.Now });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.GetCommentsAsync("episodes", EpisodeId, cancellationToken: CancellationToken.None);

            var comments = (List<CommentDto>)((OkObjectResult)result).Value!;
            Assert.That(comments, Has.Count.EqualTo(2));
            Assert.That(comments[0].HasRolledDice, Is.True);
            Assert.That(comments[0].Dices, Is.Empty);
            Assert.That(comments[0].Content, Does.Contain("dice-roll-info"));
            Assert.That(comments[1].HasRolledDice, Is.False);
            Assert.That(comments[1].Content, Does.Not.Contain("dice-roll-info"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("unknown")]
        public async Task GetComments_WithMissingOrUnknownFrom_ReturnsBadRequest(string? from)
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.GetCommentsAsync(from!, EpisodeId, cancellationToken: CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
        }

        [Test]
        public async Task GetComments_WithNullSortBy_ReturnsOldestFirst()
        {
            int firstId = await AddCommentAsync("<p>第一則</p>", withTextDice: false);
            int secondId = await AddCommentAsync("<p>第二則</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.GetCommentsAsync("episodes", EpisodeId, sortBy: null!, focusId: secondId, cancellationToken: CancellationToken.None);

            var comments = (List<CommentDto>)((OkObjectResult)result).Value!;
            Assert.That(comments.Select(c => c.CommentID), Is.EqualTo(new[] { firstId, secondId }));
        }

        [Test]
        public async Task CreateComment_WithoutFrom_ReturnsBadRequestAndSavesNothing()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.CreateCommentAsync(new CreateCommentDto { Content = "<p>留言</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(), Is.False);
        }

        [Test]
        public async Task CreateComment_WithUiDiceOnEpisode_RollsDice()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto
            {
                Content = "<p>總和 DiceTotal</p>",
                From = "episodes",
                FromID = EpisodeId,
                RollTimes = 3,
                DiceSides = 6
            };

            await controller.CreateCommentAsync(dto, CancellationToken.None);

            await using var check = _database.CreateContext();
            var comment = await check.Comments.Include(c => c.Dices).SingleAsync();
            Assert.That(comment.Dices, Has.Count.EqualTo(3));
            Assert.That(comment.Dices!.All(d => d.Sides == 6 && d.Value is >= 1 and <= 6), Is.True);
            Assert.That(comment.Content, Does.Contain($"UI's DiceTotal: {comment.Dices!.Sum(d => d.Value)}"));
            Assert.That(comment.Content, Does.Contain("此評論擲了 3 顆骰子"));
        }

        [Test]
        public async Task CreateComment_WithUiAndTextDice_MarkerShowsTotalDice()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto
            {
                Content = "<p>攻擊 Dice05D10，防禦 Dice02D06</p>",
                From = "episodes",
                FromID = EpisodeId,
                RollTimes = 3,
                DiceSides = 6
            };

            await controller.CreateCommentAsync(dto, CancellationToken.None);

            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();
            Assert.That(comment.Content, Does.Contain("data-dicecount=\"10\"").Or.Contain("data-dicecount='10'"));
            Assert.That(comment.Content, Does.Contain("此評論擲了 10 顆骰子"));
            Assert.That(comment.DiceRolledCount, Is.EqualTo(10));
        }

        /// <summary>
        /// 取出建立留言 API 回傳的留言（回傳值是匿名型別，用反射取 Comment 屬性）
        /// </summary>
        /// <param name="result">CreateCommentAsync 的結果</param>
        /// <returns>回傳給前端的留言</returns>
        private static CommentDto GetCreatedComment(IActionResult result)
        {
            var value = ((CreatedAtActionResult)result).Value!;
            return (CommentDto)value.GetType().GetProperty("Comment")!.GetValue(value)!;
        }

        [Test]
        public async Task CreateComment_WithPlainText_EscapesAndKeepsLineBreaksAndRollsDice()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var dto = new CreateCommentDto { Content = "第一行 a & b < 3\n第二行 Dice01D20 <b>不是粗體</b>", From = "episodes", FromID = EpisodeId, IsPlainText = true };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<CreatedAtActionResult>());
            await using var check = _database.CreateContext();
            var content = (await check.Comments.SingleAsync()).Content;
            Assert.That(content, Does.StartWith("<p>第一行 a &amp; b &lt; 3<br>第二行 "));
            Assert.That(content, Does.Not.Contain("Dice01D20"));
            Assert.That(content, Does.Contain("&lt;b&gt;不是粗體&lt;/b&gt;"));
            Assert.That(content, Does.Contain("此評論擲了 1 顆骰子"));
        }

        [Test]
        public async Task CreateComment_WithAnkaDeadlineByAuthor_OpensAnka()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            var deadline = System.DateTime.Now.AddDays(1);
            var dto = new CreateCommentDto { Content = "<p>主角下一步？</p>", From = "episodes", FromID = EpisodeId, AnkaDeadline = deadline };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<CreatedAtActionResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDeadline, Is.EqualTo(deadline));
        }

        [Test]
        public async Task CreateComment_WithAnkaDeadlineByReader_ReturnsForbiddenAndSavesNothing()
        {
            await AddReaderAsync();
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);
            var dto = new CreateCommentDto { Content = "<p>我也想開</p>", From = "episodes", FromID = EpisodeId, AnkaDeadline = System.DateTime.Now.AddDays(1) };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ObjectResult>().With.Property(nameof(ObjectResult.StatusCode)).EqualTo(StatusCodes.Status403Forbidden));
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(), Is.False);
        }

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public async Task CreateComment_ByAuthor_NotifiesAnkaOnlyWhenOpened(bool withAnka, int expectedCalls)
        {
            await using var context = _database.CreateContext();
            var notificationSetter = Substitute.For<INotificationSetter>();
            var controller = CreateController(context, notificationSetter: notificationSetter);
            System.DateTime? deadline = withAnka ? System.DateTime.Now.AddMinutes(10) : null;
            var dto = new CreateCommentDto { Content = "<p>第一回合</p>", From = "episodes", FromID = EpisodeId, AnkaDeadline = deadline };

            await controller.CreateCommentAsync(dto, CancellationToken.None);

            await notificationSetter.Received(expectedCalls).ForAnkaOpenedAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OpenAnka_OpenThenExtendThenClose_NotifiesOnceThenUpdatesDeadline()
        {
            int commentId = await AddCommentAsync("<p>安價</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var notificationSetter = Substitute.For<INotificationSetter>();
            var controller = CreateController(context, notificationSetter: notificationSetter);

            await controller.OpenAnkaAsync(commentId, new OpenAnkaDto { Deadline = System.DateTime.Now.AddMinutes(10) }, CancellationToken.None);
            await controller.OpenAnkaAsync(commentId, new OpenAnkaDto { Deadline = System.DateTime.Now.AddMinutes(20) }, CancellationToken.None);
            await controller.CloseAnkaAsync(commentId, CancellationToken.None);

            await notificationSetter.Received(1).ForAnkaOpenedAsync(commentId, Arg.Any<CancellationToken>());
            await notificationSetter.Received(2).ForAnkaDeadlineChangedAsync(commentId, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OpenAnka_WithPastDeadline_DoesNotNotify()
        {
            int commentId = await AddCommentAsync("<p>安價</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var notificationSetter = Substitute.For<INotificationSetter>();
            var controller = CreateController(context, notificationSetter: notificationSetter);

            var result = await controller.OpenAnkaAsync(commentId, new OpenAnkaDto { Deadline = System.DateTime.Now.AddMinutes(-1) }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await notificationSetter.DidNotReceiveWithAnyArgs().ForAnkaOpenedAsync(default, default);
        }

        [Test]
        public async Task DeleteComment_AfterAnkaDeadlineWithAnkas_ReturnsBadRequestAndKeepsComment()
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>安價</p>", withTextDice: false);
            await using (var setup = _database.CreateContext())
            {
                var comment = await setup.Comments.SingleAsync();
                comment.AnkaDeadline = System.DateTime.Now.AddMinutes(-1);
                setup.Messages.Add(new Message { CommentID = commentId, ProfileID = ReaderId, Content = "往北走", IsAnka = true });
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var result = await controller.DeleteCommentAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(c => c.CommentID == commentId), Is.True);
        }

        [Test]
        public async Task DeleteComment_WhenAnkaClosedMeanwhile_ReturnsBadRequestAndKeepsComment()
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>安價</p>", withTextDice: false);
            await using (var setup = _database.CreateContext())
            {
                (await setup.Comments.SingleAsync()).AnkaDeadline = System.DateTime.Now.AddDays(1);
                setup.Messages.Add(new Message { CommentID = commentId, ProfileID = ReaderId, Content = "往北走", IsAnka = true });
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContextWithChangeBeforeTransaction(
                other => other.Comments.Single().AnkaDeadline = System.DateTime.Now.AddSeconds(-1));

            var result = await CreateController(context).DeleteCommentAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Messages.CountAsync(m => m.CommentID == commentId), Is.EqualTo(1));
        }

        [Test]
        public async Task CreateComment_WhenFollowUpWorkFails_StillReturnsCreatedCommentAndRunsTheRest()
        {
            await using var context = _database.CreateContext();
            var missionService = Substitute.For<IMissionService>();
            missionService.CompleteAsync(default!, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("任務失敗"));
            var notificationSetter = Substitute.For<INotificationSetter>();
            // 存檔失敗的通知會留在 DbContext 裡，不能讓後面的工作再寫一次
            notificationSetter.ForCommentAsync(default!, default).ReturnsForAnyArgs(async _ =>
            {
                context.Notifications.Add(new Notification { ProfileID = "missing", Title = "通知", Url = "/" });
                await context.SaveChangesAsync();
            });
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(default, default!, default).ReturnsForAnyArgs(async _ =>
            {
                await context.SaveChangesAsync();
                return new List<Toast> { new() { Header = "成就", Body = "內容" } };
            });
            var controller = CreateController(context, notificationSetter: notificationSetter, missionService: missionService, achievementService: achievementService);
            var dto = new CreateCommentDto { Content = "<p>第一回合</p>", From = "episodes", FromID = EpisodeId, AnkaDeadline = System.DateTime.Now.AddDays(1) };

            var result = await controller.CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(GetCreatedComment(result).UserName, Is.EqualTo(AuthorId));
            Assert.That(GetToasts(result), Has.Count.EqualTo(1));
            await notificationSetter.ReceivedWithAnyArgs(1).ForAnkaOpenedAsync(default, default);
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task CreateComment_WhenAchievementsFail_ReturnsNoToasts()
        {
            await using var context = _database.CreateContext();
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("成就失敗"));
            var dto = new CreateCommentDto { Content = "<p>留言</p>", From = "episodes", FromID = EpisodeId };

            var result = await CreateController(context, achievementService: achievementService).CreateCommentAsync(dto, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<CreatedAtActionResult>());
            Assert.That(GetToasts(result), Is.Empty);
        }

        /// <summary>
        /// 讀出新增評論的回應裡解鎖的成就
        /// </summary>
        /// <param name="result">API 回應</param>
        /// <returns>成就通知</returns>
        private static List<Toast>? GetToasts(IActionResult result)
        {
            var value = ((CreatedAtActionResult)result).Value!;
            return value.GetType().GetProperty("Toasts")!.GetValue(value) as List<Toast>;
        }

        [Test]
        public async Task DeleteComment_WithVoting_ReturnsBadRequestAndKeepsCommentAndVoting()
        {
            int commentId = await AddCommentWithVotingAsync();
            await using (var setup = _database.CreateContext())
            {
                setup.Agrees.Add(new Agree { CommentID = commentId, ProfileID = AuthorId, UpdateTime = System.DateTime.Now });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();

            var result = await CreateController(context).DeleteCommentAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(c => c.CommentID == commentId), Is.True);
            Assert.That(await check.Agrees.CountAsync(), Is.EqualTo(1));
            Assert.That((await check.Votings.SingleAsync()).CommentID, Is.EqualTo(commentId));
        }

        [Test]
        public async Task DeleteComment_WithoutVoting_DeletesComment()
        {
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await using var context = _database.CreateContext();

            var result = await CreateController(context).DeleteCommentAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NoContentResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(), Is.False);
        }

        [Test]
        public async Task GetComments_WithVotingOnOneComment_OnlyThatOneCannotBeDeleted()
        {
            int votingCommentId = await AddCommentWithVotingAsync();
            int plainCommentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await using var context = _database.CreateContext();

            var controller = CreateController(context);
            var result = await controller.GetCommentsAsync("episodes", EpisodeId);

            var comments = (List<CommentDto>)((OkObjectResult)result).Value!;
            Assert.That(comments.Single(c => c.CommentID == votingCommentId).CanDelete, Is.False);
            Assert.That(comments.Single(c => c.CommentID == plainCommentId).CanDelete, Is.True);
            Assert.That(comments.Single(c => c.CommentID == votingCommentId).Voting?.Title, Is.EqualTo("接下來呢"));
            Assert.That(comments.Single(c => c.CommentID == plainCommentId).Voting, Is.Null);
        }

        [Test]
        public async Task GetComments_WhenCommentWithVotingIsBlocked_HidesVotingButStillCannotBeDeleted()
        {
            int commentId = await AddCommentWithVotingAsync();
            await using (var setup = _database.CreateContext())
            {
                await setup.Comments.ExecuteUpdateAsync(s => s.SetProperty(c => c.Block, true));
            }

            await using var context = _database.CreateContext();
            var result = await CreateController(context).GetCommentsAsync("episodes", EpisodeId);

            var comment = ((List<CommentDto>)((OkObjectResult)result).Value!).Single(c => c.CommentID == commentId);
            Assert.That(comment.Voting, Is.Null);
            Assert.That(comment.CanDelete, Is.False);
        }

        [Test]
        public async Task UpdateComment_WithNewContent_ChangesOnlyContentAndUpdateTime()
        {
            int commentId = await AddCommentAsync("<p>原本的留言</p>", withTextDice: false);
            await using (var setup = _database.CreateContext())
            {
                await setup.Comments.ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.AnkaDeadline, new DateTime(2026, 1, 2, 3, 4, 5))
                    .SetProperty(c => c.AnkaDrawnAt, new DateTime(2026, 1, 3, 3, 4, 5)));
            }

            var before = await GetCommentValuesAsync(commentId);
            await using var context = _database.CreateContext();

            var result = await CreateController(context).UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            var after = await GetCommentValuesAsync(commentId);
            Assert.That(after[nameof(Comment.Content)], Is.EqualTo("<p>改過了</p>"));
            Assert.That(after.Keys.Where(name => !Equals(after[name], before[name])), Is.EquivalentTo([nameof(Comment.Content), nameof(Comment.UpdateTime)]));
        }

        [Test]
        public async Task UpdateComment_WhenOtherFieldIsSavedMeanwhile_KeepsBothChanges()
        {
            var deadline = new DateTime(2026, 1, 2, 3, 4, 5);
            int commentId = await AddCommentAsync("<p>原本的留言</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, whileAuthorizing: () => SaveMeanwhile(c => c.AnkaDeadline = deadline));

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();
            Assert.That(comment.Content, Is.EqualTo("<p>改過了</p>"));
            Assert.That(comment.AnkaDeadline, Is.EqualTo(deadline));
        }

        [Test]
        public async Task UpdateComment_WhenBlockedMeanwhile_ReturnsForbidAndKeepsComment()
        {
            const string original = "<p>原本的留言</p>";
            int commentId = await AddCommentAsync(original, withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, whileAuthorizing: () => SaveMeanwhile(c => c.Block = true));

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<ForbidResult>());
            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();
            Assert.That(comment.Content, Is.EqualTo(original));
            Assert.That(comment.Block, Is.True);
        }

        [Test]
        public async Task UpdateComment_WhenDeletedMeanwhile_ReturnsNotFound()
        {
            int commentId = await AddCommentAsync("<p>原本的留言</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, whileAuthorizing: () =>
            {
                using var other = _database.CreateContext();
                other.Comments.ExecuteDelete();
            });

            var result = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
        }

        [Test]
        public async Task ToggleBlock_CalledTwice_BlocksThenUnblocks()
        {
            int commentId = await AddCommentAsync("<p>留言</p>", withTextDice: false);
            var before = await GetCommentValuesAsync(commentId);

            foreach (bool expected in new[] { true, false })
            {
                await using var context = _database.CreateContext();
                var result = await CreateController(context).ToggleBlockAsync(commentId, CancellationToken.None);

                Assert.That(result, Is.InstanceOf<OkObjectResult>());
                Assert.That((await GetCommentValuesAsync(commentId))[nameof(Comment.Block)], Is.EqualTo(expected));
            }

            Assert.That(await GetCommentValuesAsync(commentId), Is.EqualTo(before));
        }

        [Test]
        public async Task ToggleBlock_WhenOtherFieldsAreSavedMeanwhile_KeepsAllChanges()
        {
            var deadline = new DateTime(2026, 1, 2, 3, 4, 5);
            int commentId = await AddCommentAsync("<p>原本的留言</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, whileAuthorizing: () => SaveMeanwhile(c =>
            {
                c.Content = "<p>改過了</p>";
                c.AnkaDeadline = deadline;
            }));

            var result = await controller.ToggleBlockAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();
            Assert.That(comment.Block, Is.True);
            Assert.That(comment.Content, Is.EqualTo("<p>改過了</p>"));
            Assert.That(comment.AnkaDeadline, Is.EqualTo(deadline));
        }

        /// <summary>
        /// 用另一個 DbContext 修改唯一的那則評論並存檔，模擬 controller 讀出評論之後、存檔之前，另一個請求先存檔
        /// </summary>
        /// <param name="change">要做的修改</param>
        private void SaveMeanwhile(Action<Comment> change)
        {
            using var other = _database.CreateContext();
            change(other.Comments.Single());
            other.SaveChanges();
        }

        /// <summary>
        /// 讀出評論在資料庫裡每個欄位的值
        /// </summary>
        /// <param name="commentId">評論 ID</param>
        /// <returns>以屬性名稱為鍵的值</returns>
        private async Task<Dictionary<string, object?>> GetCommentValuesAsync(int commentId)
        {
            await using var check = _database.CreateContext();
            var values = check.Entry(await check.Comments.SingleAsync(c => c.CommentID == commentId)).CurrentValues;
            return values.Properties.ToDictionary(p => p.Name, p => values[p.Name]);
        }

        /// <summary>
        /// 新增一則作者在章節的評論，裡面有一場投票
        /// </summary>
        /// <returns>評論 ID</returns>
        private async Task<int> AddCommentWithVotingAsync()
        {
            int commentId = await AddCommentAsync("<p>第三回合</p>", withTextDice: false);
            await using var setup = _database.CreateContext();
            setup.Votings.Add(new Voting { Title = "接下來呢", EpisodeID = EpisodeId, CommentID = commentId, OwnerID = AuthorId });
            await setup.SaveChangesAsync();
            return commentId;
        }

        /// <summary>
        /// 產生送出時在上限內、消毒後超過上限的內容：消毒會替每張圖片加上 class
        /// </summary>
        /// <returns>評論的 HTML</returns>
        private static string CreateContentLongerAfterSanitizing()
        {
            const string image = "<img src=\"/a.png\">";
            return string.Concat(Enumerable.Repeat(image, Parameters.CommentHtmlLength / image.Length));
        }

        [TestCase("blocked", false)]
        [TestCase("deleted", false)]
        [TestCase("episode-deleted", false)]
        [TestCase("scheduled", false)]
        [TestCase("private", false)]
        [TestCase("private-member", true)]
        [TestCase("open", true)]
        public async Task CommentEndpoints_ByReaderAndContentState_WorkOnlyWhenPublic(string state, bool works)
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await SetStateAsync(state);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            var list = await controller.GetCommentsAsync("episodes", EpisodeId);
            var create = await controller.CreateCommentAsync(new CreateCommentDto { Content = "<p>新的</p>", From = "episodes", FromID = EpisodeId }, CancellationToken.None);
            var agree = await controller.ToggleAgreeAsync(commentId, CancellationToken.None);
            var update = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(list, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
                Assert.That(create, Is.InstanceOf(works ? typeof(CreatedAtActionResult) : typeof(NotFoundObjectResult)));
                Assert.That(agree, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
                Assert.That(update, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
            });
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.CountAsync(), Is.EqualTo(works ? 2 : 1));
            Assert.That(await check.Agrees.CountAsync(), Is.EqualTo(works ? 1 : 0));
        }

        [TestCase("open", 1)]
        [TestCase("private-member", 0)]
        public async Task CommentAndAgree_InPrivateNovel_DoNotCompleteMissions(string state, int expected)
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await SetStateAsync(state);
            await using var context = _database.CreateContext();
            var missionService = Substitute.For<IMissionService>();
            var controller = CreateController(context, ReaderId, missionService: missionService);

            await controller.CreateCommentAsync(new CreateCommentDto { Content = "<p>新的</p>", From = "episodes", FromID = EpisodeId }, CancellationToken.None);
            await controller.ToggleAgreeAsync(commentId, CancellationToken.None);

            await missionService.Received(expected).CompleteAsync(ReaderId, MissionType.LeaveComment, Arg.Any<CancellationToken>());
            await missionService.Received(expected).CompleteAsync(AuthorId, MissionType.BeAgreed, Arg.Any<CancellationToken>());
        }

        [TestCase("members-comment", false)]
        [TestCase("members-comment-member", true)]
        public async Task CommentEndpoints_WhenOnlyMembersCanComment_NonMembersCanStillAgree(string state, bool isMember)
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await SetStateAsync(state);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            var list = (OkObjectResult)await controller.GetCommentsAsync("episodes", EpisodeId);
            var create = await controller.CreateCommentAsync(new CreateCommentDto { Content = "<p>新的</p>", From = "episodes", FromID = EpisodeId }, CancellationToken.None);
            var agree = await controller.ToggleAgreeAsync(commentId, CancellationToken.None);
            var update = await controller.UpdateCommentAsync(commentId, new UpdateCommentDto { Content = "<p>改過了</p>" }, CancellationToken.None);

            var listed = ((IEnumerable<CommentDto>)list.Value!).Single();
            Assert.Multiple(() =>
            {
                Assert.That(listed.CanInteract, Is.True);
                Assert.That(listed.CanReply, Is.EqualTo(isMember));
                Assert.That(listed.CanEdit, Is.EqualTo(isMember));
                Assert.That(create, Is.InstanceOf(isMember ? typeof(CreatedAtActionResult) : typeof(NotFoundObjectResult)));
                Assert.That(agree, Is.InstanceOf<OkObjectResult>());
                Assert.That(update, Is.InstanceOf(isMember ? typeof(OkObjectResult) : typeof(NotFoundResult)));
            });
        }

        [Test]
        public async Task GetComments_ByAuthorOfBlockedNovel_ListsReadOnly()
        {
            await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await SetStateAsync("blocked");
            await using var context = _database.CreateContext();

            var result = (OkObjectResult)await CreateController(context).GetCommentsAsync("episodes", EpisodeId);

            var comment = ((IEnumerable<CommentDto>)result.Value!).Single();
            Assert.That(comment.CanInteract, Is.False);
            Assert.That(comment.CanEdit, Is.False);
        }

        /// <summary>
        /// 按讚已經存檔：後續的工作全部失敗時仍然回報成功，讀者才不會再按一次、變成收回
        /// </summary>
        [Test]
        public async Task ToggleAgree_WhenFollowUpWorkFails_StillSucceeds()
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await using var context = _database.CreateContext();
            var missionService = Substitute.For<IMissionService>();
            missionService.CompleteAsync(default!, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("任務失敗"));
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("成就失敗"));
            var notificationSetter = Substitute.For<INotificationSetter>();

            var result = await CreateController(context, ReaderId, notificationSetter, missionService: missionService, achievementService: achievementService)
                .ToggleAgreeAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await notificationSetter.Received(1).ForCommentAgreedAsync(Arg.Is<Comment>(c => c.CommentID == commentId), ReaderId, Arg.Any<List<Toast>>(), Arg.Any<CancellationToken>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Agrees.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task ToggleAgree_WhenAlreadyAgreedAndNovelBlocked_StillRemovesAgree()
        {
            await AddReaderAsync();
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            await using (var setup = _database.CreateContext())
            {
                setup.Agrees.Add(new Agree { CommentID = commentId, ProfileID = ReaderId });
                await setup.SaveChangesAsync();
            }

            await SetStateAsync("blocked");
            await using var context = _database.CreateContext();

            var result = await CreateController(context, ReaderId).ToggleAgreeAsync(commentId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Agrees.AnyAsync(), Is.False);
        }

        [Test]
        public async Task DeleteComment_WhenBlocked_KeepsComment()
        {
            int commentId = await AddCommentAsync("<p>評論</p>", withTextDice: false);
            SaveMeanwhile(c => c.Block = true);
            await using var context = _database.CreateContext();

            var result = await CreateController(context).DeleteCommentAsync(commentId, CancellationToken.None);

            Assert.That((result as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            await using var check = _database.CreateContext();
            Assert.That(await check.Comments.AnyAsync(), Is.True);
        }

        /// <summary>
        /// 設定章節或小說的狀態
        /// </summary>
        /// <param name="state">狀態</param>
        private async Task SetStateAsync(string state)
        {
            await using var setup = _database.CreateContext();
            var episode = await setup.Episodes.Include(e => e.Novel).SingleAsync(e => e.EpisodeID == EpisodeId);
            episode.Novel!.Block = state == "blocked";
            episode.Novel.IsDeleted = state == "deleted";
            episode.IsDeleted = state == "episode-deleted";
            episode.PublishAt = state == "scheduled" ? DateTime.UtcNow.AddDays(1) : null;
            episode.Novel.Visibility = state.StartsWith("private") ? NovelVisibility.MembersOnly : NovelVisibility.Public;
            episode.Novel.CommentPolicy = state.StartsWith("members-comment") ? NovelCommentPolicy.MembersOnly : NovelCommentPolicy.Everyone;
            if (state.EndsWith("-member"))
            {
                setup.NovelMembers.Add(new NovelMember { NovelId = episode.NovelID, ProfileId = ReaderId, JoinedAt = DateTime.UtcNow });
            }

            await setup.SaveChangesAsync();
        }

        /// <summary>
        /// 新增一位讀者
        /// </summary>
        private async Task AddReaderAsync()
        {
            await using var setup = _database.CreateContext();
            setup.Users.Add(new InvolverUser { Id = ReaderId, UserName = ReaderId, Email = "reader@example.test" });
            setup.Profiles.Add(new Profile { ProfileID = ReaderId, UserName = ReaderId, SeqNo = 2 });
            await setup.SaveChangesAsync();
        }

        /// <summary>
        /// 新增一則作者在章節的留言
        /// </summary>
        /// <param name="content">留言內容</param>
        /// <param name="withTextDice">是否有擲過文字骰（DiceRolledCount 設成 1，不建立骰子資料列，和建立留言時相同）</param>
        /// <returns>留言 ID</returns>
        private async Task<int> AddCommentAsync(string content, bool withTextDice)
        {
            await using var setup = _database.CreateContext();
            var comment = new Comment { Content = content, ProfileID = AuthorId, EpisodeID = EpisodeId, UpdateTime = System.DateTime.Now };
            if (withTextDice)
            {
                comment.DiceRolledCount = 1;
            }

            setup.Comments.Add(comment);
            await setup.SaveChangesAsync();
            return comment.CommentID;
        }

        /// <summary>
        /// 建立以作者登入、所有權限檢查都通過的 controller
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>controller</returns>
        /// <param name="userId">登入的使用者，預設是作者</param>
        /// <param name="notificationSetter">要檢查通知時傳入；預設是什麼都不做的替身</param>
        /// <param name="whileAuthorizing">檢查權限時執行的動作，這時 controller 已經讀出評論、還沒存檔</param>
        /// <param name="missionService">要控制任務時傳入；預設是什麼都不做的替身</param>
        /// <param name="achievementService">要控制成就時傳入；預設不解鎖任何成就</param>
        private static CommentsApiController CreateController(ApplicationDbContext context, string userId = AuthorId, INotificationSetter? notificationSetter = null, Action? whileAuthorizing = null, IMissionService? missionService = null, IAchievementService? achievementService = null)
        {
            var userManager = new UserManager<InvolverUser>(
                new UserStore<InvolverUser>(context),
                Options.Create(new IdentityOptions()),
                new PasswordHasher<InvolverUser>(),
                [],
                [],
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                NullLogger<UserManager<InvolverUser>>.Instance);

            var authorizationService = Substitute.For<IAuthorizationService>();
            authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(_ =>
                {
                    whileAuthorizing?.Invoke();
                    return AuthorizationResult.Success();
                });

            if (achievementService == null)
            {
                achievementService = Substitute.For<IAchievementService>();
                achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => new List<Toast>());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test");

            return new CommentsApiController(
                context,
                userManager,
                authorizationService,
                notificationSetter ?? Substitute.For<INotificationSetter>(),
                achievementService,
                missionService ?? Substitute.For<IMissionService>(),
                Substitute.For<ICoreReaderService>(),
                new AnkaService(context, TimeProvider.System),
                new VotingSummaryService(context, TimeProvider.System),
                NullLogger<CommentsApiController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
                }
            };
        }
    }
}
