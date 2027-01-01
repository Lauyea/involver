using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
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
using Involver.Controllers;
using Involver.Models.ViewModels;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// VotingsApiController 的測試：免費投票（票價 0）、負數票價、章節沒有投票時的回應、放在評論裡的投票
    /// </summary>
    [TestFixture]
    public class VotingsApiControllerTests
    {
        private const string ReaderId = "reader";
        private const string AuthorId = "author";
        private const int EpisodeId = 1;
        private const int EpisodeWithoutVotingId = 2;
        private const int FreeVotingId = 1;
        private const int FreeOptionId = 1;

        private SqliteTestDatabase _database = null!;
        private ICoinService _coinService = null!;
        private IMissionService _missionService = null!;
        private INotificationSetter _notificationSetter = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _coinService = Substitute.For<ICoinService>();
            _missionService = Substitute.For<IMissionService>();
            _notificationSetter = Substitute.For<INotificationSetter>();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = ReaderId, UserName = ReaderId });
            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = ReaderId, UserName = ReaderId, SeqNo = 1 });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 2 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "測試創作", Introduction = "介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeWithoutVotingId, Title = "第二章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Votings.Add(new Voting
            {
                VotingID = FreeVotingId,
                Title = "免費投票",
                Policy = PolicyType.Equality,
                Limit = LimitType.Time,
                Threshold = 0,
                DeadLine = DateTime.Now.AddDays(1),
                EpisodeID = EpisodeId,
                OwnerID = AuthorId,
            });
            context.NormalOptions.Add(new NormalOption { NormalOptionID = FreeOptionId, Content = "選項一", VotingID = FreeVotingId });
            context.NormalOptions.Add(new NormalOption { NormalOptionID = 2, Content = "選項二", VotingID = FreeVotingId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task CastVote_WithVirtualCoins_RecordsTimeAndCoinType()
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Votings.Add(new Voting
                {
                    VotingID = 2,
                    Title = "付費投票",
                    Policy = PolicyType.Equality,
                    Limit = LimitType.Time,
                    Threshold = 10,
                    DeadLine = DateTime.Now.AddDays(1),
                    EpisodeID = EpisodeId,
                    OwnerID = AuthorId,
                });
                setup.NormalOptions.Add(new NormalOption { NormalOptionID = 3, Content = "選項三", VotingID = 2 });
                await setup.SaveChangesAsync();
            }

            _coinService.TrySpendAsync(ReaderId, 10, Arg.Any<CoinTransactionInfo>(), true, Arg.Any<CancellationToken>()).Returns(true);
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);
            var before = DateTime.UtcNow;

            var result = await controller.CastVoteAsync(new CastVoteApiViewModel { VotingId = 2, OptionId = 3, Value = 10, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            var vote = await check.Votes.SingleAsync();
            Assert.That(vote.CoinType, Is.EqualTo(DataAccess.Models.StatisticalData.CoinType.Virtual));
            Assert.That(vote.CreatedAt, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(DateTime.UtcNow));
            Assert.That(vote.RevokedAt, Is.Null);
        }

        /// <summary>
        /// 前面的檢查通過後，投票在扣款時才結束、過期或達到上限：這一票不計入
        /// </summary>
        [TestCase("ended")]
        [TestCase("expired")]
        [TestCase("number-limit")]
        [TestCase("coin-limit")]
        public async Task CastVote_WhenVotingClosesBeforeCounting_RejectsVote(string change)
        {
            await using var context = _database.CreateContext();
            await context.Votings.ExecuteUpdateAsync(s => s.SetProperty(v => v.Threshold, 10));
            _coinService.TrySpendAsync(ReaderId, 10, Arg.Any<CoinTransactionInfo>(), true, Arg.Any<CancellationToken>()).Returns(async _ =>
            {
                await context.Votings.ExecuteUpdateAsync(s => s
                    .SetProperty(v => v.End, change == "ended")
                    .SetProperty(v => v.DeadLine, DateTime.Now.AddMinutes(change == "expired" ? -1 : 60))
                    .SetProperty(v => v.Limit, change == "number-limit" ? LimitType.Number : change == "coin-limit" ? LimitType.Value : LimitType.Time)
                    .SetProperty(v => v.NumberLimit, 5)
                    .SetProperty(v => v.TotalNumber, 5)
                    .SetProperty(v => v.CoinLimit, 50)
                    .SetProperty(v => v.TotalCoins, 50));
                return true;
            });

            var result = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 10, IsVirtual = true });

            Assert.That((result as BadRequestObjectResult)?.Value, Is.EqualTo("投票已經結束了。"));
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(), Is.Zero);
            await _missionService.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default, default);
        }

        [Test]
        public async Task CastVote_WhenTimeVotingHasNoDeadline_StillCountsVote()
        {
            await using var context = _database.CreateContext();
            await context.Votings.ExecuteUpdateAsync(s => s.SetProperty(v => v.DeadLine, (DateTime?)null));

            var result = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
        }

        [Test]
        public async Task CreateVoting_WhenPolicyIsUndefined_ReturnsBadRequest()
        {
            await using var context = _database.CreateContext();
            var voting = NewVoting(commentId: null);
            voting.Policy = (PolicyType)99;

            var result = await CreateController(context, AuthorId).CreateVotingAsync(voting);

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(await context.Votings.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task CreateVoting_WhenTimeLimitHasNoDeadline_ReturnsBadRequest()
        {
            await using var context = _database.CreateContext();
            var voting = NewVoting(commentId: null);
            voting.Limit = LimitType.Time;
            voting.DeadLine = null;

            var result = await CreateController(context, AuthorId).CreateVotingAsync(voting);

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(await context.Votings.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task CastVote_WhenFreeVote_RecordsTimeWithoutCoinType()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            await controller.CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true });

            await using var check = _database.CreateContext();
            var vote = await check.Votes.SingleAsync();
            Assert.That(vote.CoinType, Is.Null);
            Assert.That(vote.CreatedAt, Is.Not.Null);
        }

        [Test]
        public async Task GetByEpisodeId_WhenVoteIsRevoked_DoesNotCountIt()
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Votes.Add(new Vote { OwnerID = ReaderId, NormalOptionID = FreeOptionId, Value = 0, RevokedAt = DateTime.UtcNow });
                setup.Votes.Add(new Vote { OwnerID = AuthorId, NormalOptionID = FreeOptionId, Value = 0 });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            var result = await controller.GetByEpisodeIdAsync(EpisodeId);

            var json = System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)result.Result!).Value);
            Assert.That(json, Does.Contain("\"VotesCount\":1"));
            Assert.That(json, Does.Contain("\"TotalNumber\":1"));
        }

        /// <summary>
        /// 建立以指定使用者登入的 controller；userId 為 null 時是未登入
        /// </summary>
        private VotingsApiController CreateController(ApplicationDbContext context, string? userId, bool failAchievements = false)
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

            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>()).Returns(_ => failAchievements ? throw new InvalidOperationException("成就失敗") : new List<Toast>());

            var identity = userId == null
                ? new ClaimsIdentity()
                : new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test");

            return new VotingsApiController(context, userManager, achievementService, _coinService, _missionService, new VotingEndService(context, TimeZoneInfo.Local), _notificationSetter, NullLogger<VotingsApiController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
                }
            };
        }

        /// <summary>
        /// 票與投票都已經存檔：成就失敗時仍然回報成功，讀者才不會以為沒投成，作者也不會重送而多出一場投票
        /// </summary>
        [TestCase(FreeVotingId, FreeOptionId, 0)]
        [TestCase(2, 3, 10)]
        public async Task CastVote_WhenAchievementsFail_StillSucceeds(int votingId, int optionId, int value)
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Votings.Add(new Voting { VotingID = 2, Title = "付費投票", Policy = PolicyType.Equality, Limit = LimitType.Time, Threshold = 10, DeadLine = DateTime.Now.AddDays(1), EpisodeID = EpisodeId, OwnerID = AuthorId });
                setup.NormalOptions.Add(new NormalOption { NormalOptionID = 3, Content = "選項三", VotingID = 2 });
                await setup.SaveChangesAsync();
            }

            _coinService.TrySpendAsync(ReaderId, value, Arg.Any<CoinTransactionInfo>(), true, Arg.Any<CancellationToken>()).Returns(true);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, ReaderId, failAchievements: true)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = votingId, OptionId = optionId, Value = value, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task CreateVoting_WhenAchievementsFail_StillReturnsCreated()
        {
            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId, failAchievements: true).CreateVotingAsync(NewVoting(commentId: null));

            Assert.That(result.Result, Is.InstanceOf<CreatedResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votings.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task CastVote_WhenDeadlinePassedButVotingNotEnded_RejectsVoteAndEndsVoting()
        {
            await using (var setup = _database.CreateContext())
            {
                var voting = await setup.Votings.SingleAsync(v => v.VotingID == FreeVotingId);
                voting.DeadLine = DateTime.Now.AddMinutes(-1);
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var result = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true });

            await using var check = _database.CreateContext();
            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(await check.Votes.CountAsync(), Is.Zero);
            Assert.That((await check.Votings.SingleAsync(v => v.VotingID == FreeVotingId)).End, Is.True);
        }

        [Test]
        public async Task CastVote_WhenVoteReachesNumberLimit_EndsVoting()
        {
            await using (var setup = _database.CreateContext())
            {
                var voting = await setup.Votings.SingleAsync(v => v.VotingID == FreeVotingId);
                voting.Limit = LimitType.Number;
                voting.NumberLimit = 1;
                voting.DeadLine = null;
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var result = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true });

            await using var check = _database.CreateContext();
            var ended = await check.Votings.SingleAsync(v => v.VotingID == FreeVotingId);
            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            Assert.That(ended.End, Is.True);
            Assert.That(ended.EndedAt, Is.Not.Null);
        }

        [Test]
        public async Task CastVote_WhenThresholdIsZero_RecordsVoteWithoutSpendingCoins()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            var result = await controller.CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            var vote = await check.Votes.SingleAsync();
            Assert.That(vote.OwnerID, Is.EqualTo(ReaderId));
            Assert.That(vote.Value, Is.EqualTo(0));
            Assert.That((await check.Votings.SingleAsync()).TotalNumber, Is.EqualTo(1));
            await _coinService.DidNotReceiveWithAnyArgs().TrySpendAsync(default!, default, default!, default, default);
            await _coinService.DidNotReceiveWithAnyArgs().AddNovelCoinsAsync(default, default, default);
            await _missionService.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default, default);
        }

        /// <summary>
        /// 依序投兩次會被前面的 alreadyVoted 擋下；併發時靠鎖定投票者資料列後的重新檢查，SQLite 無法重現 SQL Server 的資料列鎖定
        /// </summary>
        [Test]
        public async Task CastVote_WhenFreeVoteCastTwiceInSequence_RejectsSecondVote()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);
            var vote = new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = 0, IsVirtual = true };

            await controller.CastVoteAsync(vote);
            var second = await controller.CastVoteAsync(vote);

            Assert.That(second, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task CastVote_WhenValueIsNegative_ReturnsBadRequest()
        {
            await using (var setup = _database.CreateContext())
            {
                var voting = await setup.Votings.SingleAsync();
                voting.Policy = PolicyType.Liberty;
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context, ReaderId);

            var result = await controller.CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId, Value = -5, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(), Is.EqualTo(0));
        }

        [Test]
        public async Task CreateVoting_WhenThresholdIsNegative_ReturnsBadRequest()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, AuthorId);

            var result = await controller.CreateVotingAsync(new CreateVotingViewModel
            {
                EpisodeId = EpisodeWithoutVotingId,
                Title = "負數票價",
                Policy = PolicyType.Equality,
                Limit = LimitType.Time,
                Threshold = -1,
                DeadLine = DateTime.Now.AddDays(1),
                Options = [new CreateOptionViewModel { Content = "選項一" }, new CreateOptionViewModel { Content = "選項二" }],
            });

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
        }

        [Test]
        public async Task CreateVoting_WhenFreeVotingUsesValueLimit_ReturnsBadRequest()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, AuthorId);

            var result = await controller.CreateVotingAsync(new CreateVotingViewModel
            {
                EpisodeId = EpisodeWithoutVotingId,
                Title = "免費限值",
                Policy = PolicyType.Equality,
                Limit = LimitType.Value,
                Threshold = 0,
                CoinLimit = 1000,
                Options = [new CreateOptionViewModel { Content = "選項一" }, new CreateOptionViewModel { Content = "選項二" }],
            });

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votings.CountAsync(), Is.EqualTo(1));
        }

        [TestCase(60, true)]
        [TestCase(61, false)]
        public void CreateOptionViewModel_ContentLength_IsLimitedTo60(int length, bool isValid)
        {
            var option = new CreateOptionViewModel { Content = new string('字', length) };

            Assert.That(Validator.TryValidateObject(option, new ValidationContext(option), null, validateAllProperties: true), Is.EqualTo(isValid));
        }

        [Test]
        public async Task GetByEpisodeId_WhenEpisodeHasNoVoting_ReturnsEmptyList()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, null);

            var result = await controller.GetByEpisodeIdAsync(EpisodeWithoutVotingId);

            var ok = result.Result as OkObjectResult;
            Assert.That(ok, Is.Not.Null);
            Assert.That(((IEnumerable<object>)ok!.Value!).Count(), Is.EqualTo(0));
        }

        [Test]
        public async Task CreateVoting_WithoutCommentId_CreatesEpisodeVoting()
        {
            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: null));

            Assert.That(result.Result, Is.InstanceOf<CreatedResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Votings.SingleAsync(v => v.VotingID != FreeVotingId)).CommentID, Is.Null);
            await _notificationSetter.DidNotReceiveWithAnyArgs().ForVotingOpenedAsync(default, default);
        }

        [Test]
        public async Task CreateVoting_OnOwnComment_SavesCommentId()
        {
            await AddCommentAsync(10);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: 10));

            Assert.That(result.Result, Is.InstanceOf<CreatedResult>());
            await using var check = _database.CreateContext();
            var voting = await check.Votings.Include(v => v.NormalOptions).SingleAsync(v => v.VotingID != FreeVotingId);
            Assert.That(voting.CommentID, Is.EqualTo(10));
            Assert.That(voting.EpisodeID, Is.EqualTo(EpisodeId));
            Assert.That(voting.NormalOptions, Has.Count.EqualTo(2));
            await _notificationSetter.Received(1).ForVotingOpenedAsync(10, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task CreateVoting_WhenNotifyingReadersFails_StillReturnsCreatedVoting()
        {
            await AddCommentAsync(10);
            _notificationSetter.ForVotingOpenedAsync(10, Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("通知失敗")));
            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: 10));

            using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize((result.Result as CreatedResult)?.Value));
            Assert.That(json.RootElement.GetProperty("CommentID").GetInt32(), Is.EqualTo(10));
            Assert.That(json.RootElement.GetProperty("Options").EnumerateArray().Select(o => o.GetProperty("Content").GetString()), Is.EqualTo(new[] { "往北走", "往南走" }));
            await using var check = _database.CreateContext();
            Assert.That(await check.Votings.CountAsync(v => v.CommentID == 10), Is.EqualTo(1));
        }

        [TestCase(60, false)]
        [TestCase(-1, true)]
        public async Task GetByEpisodeId_BeforeJobEndsVoting_UsesDeadlineToTellWhetherItEnded(int minutesLeft, bool isEnded)
        {
            await using (var setup = _database.CreateContext())
            {
                (await setup.Votings.SingleAsync()).DeadLine = DateTime.Now.AddMinutes(minutesLeft);
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var result = await CreateController(context, null).GetByEpisodeIdAsync(EpisodeId);

            using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)result.Result!).Value));
            var voting = json.RootElement[0];
            var remaining = voting.GetProperty("RemainingMilliseconds");
            Assert.That(voting.GetProperty("End").GetBoolean(), Is.EqualTo(isEnded));
            Assert.That(remaining.ValueKind == System.Text.Json.JsonValueKind.Null, Is.EqualTo(isEnded));
        }

        /// <summary>
        /// 不能放投票的評論：不存在、別的章節、別人的、已封鎖、已經開放安價（截止了也算）
        /// </summary>
        [TestCase("missing", StatusCodes.Status404NotFound)]
        [TestCase("otherEpisode", StatusCodes.Status404NotFound)]
        [TestCase("reader", StatusCodes.Status403Forbidden)]
        [TestCase("blocked", StatusCodes.Status400BadRequest)]
        [TestCase("openAnka", StatusCodes.Status409Conflict)]
        [TestCase("closedAnka", StatusCodes.Status409Conflict)]
        public async Task CreateVoting_OnInvalidComment_ReturnsErrorAndSavesNothing(string state, int expectedStatus)
        {
            if (state != "missing")
            {
                await AddCommentAsync(10, comment =>
                {
                    comment.EpisodeID = state == "otherEpisode" ? EpisodeWithoutVotingId : EpisodeId;
                    comment.ProfileID = state == "reader" ? ReaderId : AuthorId;
                    comment.Block = state == "blocked";
                    comment.AnkaDeadline = state switch
                    {
                        "openAnka" => DateTime.Now.AddHours(1),
                        "closedAnka" => DateTime.Now.AddHours(-1),
                        _ => null,
                    };
                });
            }

            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: 10));

            Assert.That((result.Result as ObjectResult)?.StatusCode, Is.EqualTo(expectedStatus));
            await using var check = _database.CreateContext();
            Assert.That(await check.Votings.CountAsync(), Is.EqualTo(1));
            Assert.That(await check.NormalOptions.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task CreateVoting_WhenCommentAlreadyHasEndedVoting_ReturnsConflict()
        {
            await AddCommentAsync(10);
            await AddCommentVotingAsync(2, commentId: 10, end: true);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: 10));

            Assert.That(result.Result, Is.InstanceOf<ConflictObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votings.CountAsync(v => v.CommentID == 10), Is.EqualTo(1));
        }

        [Test]
        public async Task SaveChanges_SecondVotingOnSameComment_ThrowsDbUpdateException()
        {
            await AddCommentAsync(10);
            await AddCommentVotingAsync(2, commentId: 10);

            Assert.That(() => AddCommentVotingAsync(3, commentId: 10), Throws.InstanceOf<DbUpdateException>());
        }

        [Test]
        public async Task GetByEpisodeId_WithEpisodeAndCommentVotings_ReturnsCommentId()
        {
            await AddCommentAsync(10);
            await AddCommentVotingAsync(2, commentId: 10);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, null).GetByEpisodeIdAsync(EpisodeId);

            var json = System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)result.Result!).Value);
            Assert.That(json, Does.Contain("\"VotingID\":2,\"CommentID\":10"));
            Assert.That(json, Does.Contain("\"VotingID\":1,\"CommentID\":null"));
        }

        [Test]
        public async Task GetByEpisodeId_WhenCommentIsBlocked_HidesOnlyItsVoting()
        {
            await AddCommentAsync(10, comment => comment.Block = true);
            await AddCommentVotingAsync(2, commentId: 10);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, null).GetByEpisodeIdAsync(EpisodeId);

            var json = System.Text.Json.JsonSerializer.Serialize(((OkObjectResult)result.Result!).Value);
            Assert.That(json, Does.Contain("\"VotingID\":1,"));
            Assert.That(json, Does.Not.Contain("\"VotingID\":2,"));
        }

        [Test]
        public async Task CastVote_OnCommentVoting_RecordsVote()
        {
            await AddCommentAsync(10);
            await AddCommentVotingAsync(2, commentId: 10);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, ReaderId).CastVoteAsync(new CastVoteApiViewModel { VotingId = 2, OptionId = 20, Value = 0, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Votes.SingleAsync()).NormalOptionID, Is.EqualTo(20));
        }

        [Test]
        public async Task CastVote_WhenCommentIsBlocked_ReturnsBadRequestAndKeepsExistingVotes()
        {
            await AddCommentAsync(10);
            await AddCommentVotingAsync(2, commentId: 10);
            await using (var setup = _database.CreateContext())
            {
                setup.Votes.Add(new Vote { OwnerID = AuthorId, NormalOptionID = 20, Value = 0 });
                (await setup.Comments.SingleAsync()).Block = true;
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();

            var result = await CreateController(context, ReaderId).CastVoteAsync(new CastVoteApiViewModel { VotingId = 2, OptionId = 20, Value = 0, IsVirtual = true });

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Votes.SingleAsync()).OwnerID, Is.EqualTo(AuthorId));
        }

        /// <summary>
        /// 第一章的免費限時投票
        /// </summary>
        /// <param name="commentId">要放投票的評論；章節投票為 null</param>
        private static CreateVotingViewModel NewVoting(int? commentId) => new()
        {
            EpisodeId = EpisodeId,
            CommentId = commentId,
            Title = "接下來呢",
            Policy = PolicyType.Equality,
            Limit = LimitType.Time,
            Threshold = 0,
            DeadLine = DateTime.Now.AddDays(1),
            Options = [new CreateOptionViewModel { Content = "往北走" }, new CreateOptionViewModel { Content = "往南走" }],
        };

        [Test]
        public async Task CastVote_ByAuthorOnScheduledEpisode_ReturnsNotFound()
        {
            await using (var setup = _database.CreateContext())
            {
                await setup.Episodes.ExecuteUpdateAsync(s => s.SetProperty(e => e.PublishAt, DateTime.UtcNow.AddDays(1)));
            }

            await using var context = _database.CreateContext();

            var cast = await CreateController(context, AuthorId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId });

            Assert.That(cast, Is.InstanceOf<NotFoundObjectResult>());
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task ReaderVotingEndpoints_InPrivateNovel_WorkOnlyForMembers(bool isMember, bool works)
        {
            await using (var setup = _database.CreateContext())
            {
                await setup.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, NovelVisibility.MembersOnly));
                if (isMember)
                {
                    var novelId = await setup.Novels.Select(n => n.NovelID).SingleAsync();
                    setup.NovelMembers.Add(new NovelMember { NovelId = novelId, ProfileId = ReaderId, JoinedAt = DateTime.UtcNow });
                    await setup.SaveChangesAsync();
                }
            }

            await using var context = _database.CreateContext();

            var list = await CreateController(context, ReaderId).GetByEpisodeIdAsync(EpisodeId);
            var cast = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId });

            Assert.That(list.Result, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
            Assert.That(cast, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundObjectResult)));
        }

        [TestCase("open", true)]
        [TestCase("blocked", false)]
        [TestCase("deleted", false)]
        [TestCase("episode-deleted", false)]
        public async Task VotingEndpoints_ByContentState_WorkOnlyWhenPublic(string state, bool works)
        {
            await using (var setup = _database.CreateContext())
            {
                await setup.Novels.ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Block, state == "blocked")
                    .SetProperty(n => n.IsDeleted, state == "deleted"));
                await setup.Episodes.ExecuteUpdateAsync(s => s.SetProperty(e => e.IsDeleted, state == "episode-deleted"));
            }

            await using var context = _database.CreateContext();

            var list = await CreateController(context, ReaderId).GetByEpisodeIdAsync(EpisodeId);
            var cast = await CreateController(context, ReaderId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = FreeVotingId, OptionId = FreeOptionId });
            var create = await CreateController(context, AuthorId).CreateVotingAsync(NewVoting(commentId: null));

            Assert.Multiple(() =>
            {
                Assert.That(list.Result, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
                Assert.That(cast, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundObjectResult)));
                Assert.That(create.Result is NotFoundObjectResult, Is.EqualTo(!works));
            });
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(), Is.EqualTo(works ? 1 : 0));
            Assert.That(await check.Votings.CountAsync(), Is.EqualTo(works ? 2 : 1));
        }

        /// <summary>
        /// 在第一章新增一則作者的評論
        /// </summary>
        /// <param name="id">評論 ID</param>
        /// <param name="configure">要另外設定的欄位</param>
        private async Task AddCommentAsync(int id, Action<Comment>? configure = null)
        {
            await using var setup = _database.CreateContext();
            var comment = new Comment { CommentID = id, Content = "<p>第三回合</p>", ProfileID = AuthorId, EpisodeID = EpisodeId, UpdateTime = DateTime.Now };
            configure?.Invoke(comment);
            setup.Comments.Add(comment);
            await setup.SaveChangesAsync();
        }

        /// <summary>
        /// 在評論裡新增一場免費投票，選項 ID 是投票 ID 的 10 倍
        /// </summary>
        /// <param name="id">投票 ID</param>
        /// <param name="commentId">評論 ID</param>
        /// <param name="end">是否已經結束</param>
        private async Task AddCommentVotingAsync(int id, int commentId, bool end = false)
        {
            await using var setup = _database.CreateContext();
            setup.Votings.Add(new Voting
            {
                VotingID = id,
                Title = $"評論投票{id}",
                Policy = PolicyType.Equality,
                Limit = LimitType.Time,
                Threshold = 0,
                DeadLine = DateTime.Now.AddDays(1),
                End = end,
                EpisodeID = EpisodeId,
                CommentID = commentId,
                OwnerID = AuthorId,
                NormalOptions = [new NormalOption { NormalOptionID = id * 10, Content = "往北走" }],
            });
            await setup.SaveChangesAsync();
        }

        [TestCase(ReaderId, 1)]
        [TestCase(AuthorId, 0)]
        public async Task CastVote_WithRealCoins_SharesRevenueOnlyWhenVoterIsNotAuthor(string voterId, int expectedShares)
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Votings.Add(new Voting
                {
                    VotingID = 2,
                    Title = "付費投票",
                    Policy = PolicyType.Equality,
                    Limit = LimitType.Time,
                    Threshold = 10,
                    DeadLine = DateTime.Now.AddDays(1),
                    EpisodeID = EpisodeId,
                    OwnerID = AuthorId,
                });
                setup.NormalOptions.Add(new NormalOption { NormalOptionID = 3, Content = "選項三", VotingID = 2 });
                await setup.SaveChangesAsync();
            }

            _coinService.TrySpendAsync(voterId, 10, Arg.Any<CoinTransactionInfo>(), false, Arg.Any<CancellationToken>()).Returns(true);
            await using var context = _database.CreateContext();

            var result = await CreateController(context, voterId)
                .CastVoteAsync(new CastVoteApiViewModel { VotingId = 2, OptionId = 3, Value = 10, IsVirtual = false });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Votes.CountAsync(v => v.OwnerID == voterId), Is.EqualTo(1), "作者的票一樣算數");
            await _coinService.Received(expectedShares).AddCreatorIncomeAsync(
                AuthorId, 10 * Parameters.EqualityShareRatio, Arg.Any<CoinTransactionInfo>(), Arg.Any<CancellationToken>());
        }
    }
}
