using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #426：評論區與章節頁列表用的投票摘要
    /// </summary>
    [TestFixture]
    public class VotingSummaryServiceTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const int EpisodeId = 1;

        /// <summary>
        /// 測試的「現在」：2026/12/20 12:00（台灣時間）
        /// </summary>
        private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            int seqNo = 1;
            foreach (var id in new[] { AuthorId, ReaderId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }

            context.Novels.Add(new Novel { NovelID = 1, Title = "測試創作", Introduction = "介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = 2, Title = "第二章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Comments.Add(new Comment { CommentID = 10, Content = "第一回合", ProfileID = AuthorId, EpisodeID = EpisodeId });
            context.Comments.Add(new Comment { CommentID = 11, Content = "第二回合", ProfileID = AuthorId, EpisodeID = EpisodeId, Block = true });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetByEpisodeAsync_WithBothKinds_ListsUnblockedOfThatEpisode()
        {
            await AddVotingAsync(1, commentId: null);
            await AddVotingAsync(2, commentId: 10);
            await AddVotingAsync(3, commentId: 11);
            await AddVotingAsync(4, commentId: null, episodeId: 2);

            await using var context = _database.CreateContext();
            var votings = await CreateService(context).GetByEpisodeAsync(EpisodeId, null);

            Assert.That(votings.Select(v => (v.VotingId, v.CommentId)), Is.EqualTo(new (int, int?)[] { (1, null), (2, 10) }));
        }

        [Test]
        public async Task GetByCommentsAsync_WithBlockedAndPlainComments_ReturnsOnlyVisibleVotings()
        {
            await AddVotingAsync(1, commentId: null);
            await AddVotingAsync(2, commentId: 10);
            await AddVotingAsync(3, commentId: 11);

            await using var context = _database.CreateContext();
            var votings = await CreateService(context).GetByCommentsAsync([10, 11, 12], null);

            Assert.That(votings.Keys, Is.EqualTo(new[] { 10 }));
            Assert.That(votings[10].VotingId, Is.EqualTo(2));
        }

        [TestCase(1.5, false, true, 2, TestName = "GetByEpisodeAsync_BeforeDeadline_IsOpenAndRoundsRemainingUp")]
        [TestCase(0, false, false, null, TestName = "GetByEpisodeAsync_AtDeadlineBeforeJobRuns_IsClosed")]
        [TestCase(60000, true, false, null, TestName = "GetByEpisodeAsync_WhenEnded_IsClosed")]
        public async Task GetByEpisodeAsync_TimeLimited_DependsOnDeadline(double millisecondsLeft, bool end, bool isOpen, long? remaining)
        {
            await AddVotingAsync(1, commentId: null, configure: v =>
            {
                v.DeadLine = Now.AddMilliseconds(millisecondsLeft);
                v.End = end;
            });

            await using var context = _database.CreateContext();
            var voting = (await CreateService(context).GetByEpisodeAsync(EpisodeId, null)).Single();

            Assert.That((voting.IsOpen, voting.RemainingMilliseconds), Is.EqualTo((isOpen, remaining)));
            Assert.That(voting.ClosingText, Does.EndWith(" 截止"));
        }

        [TestCase(LimitType.Number, "滿 10 票截止")]
        [TestCase(LimitType.Value, "滿 100 In 幣截止")]
        public async Task GetByEpisodeAsync_WithoutDeadline_ShowsLimitWithoutCountdown(LimitType limit, string closingText)
        {
            await AddVotingAsync(1, commentId: null, configure: v =>
            {
                v.Limit = limit;
                v.DeadLine = null;
                v.NumberLimit = limit == LimitType.Number ? 10 : null;
                v.CoinLimit = limit == LimitType.Value ? 100 : null;
            });

            await using var context = _database.CreateContext();
            var voting = (await CreateService(context).GetByEpisodeAsync(EpisodeId, null)).Single();

            Assert.That((voting.IsOpen, voting.RemainingMilliseconds, voting.ClosingText), Is.EqualTo((true, (long?)null, closingText)));
        }

        [Test]
        public async Task GetByEpisodeAsync_WithRevokedVote_ExcludesItFromCountButKeepsHasVoted()
        {
            await AddVotingAsync(1, commentId: null, configure: v => v.NormalOptions!.First().Votes =
            [
                new Vote { OwnerID = AuthorId, Value = 0 },
                new Vote { OwnerID = ReaderId, Value = 0, RevokedAt = DateTime.UtcNow }
            ]);
            await AddVotingAsync(2, commentId: null);

            await using var context = _database.CreateContext();
            var service = CreateService(context);
            var forReader = await service.GetByEpisodeAsync(EpisodeId, ReaderId);
            var forAnonymous = await service.GetByEpisodeAsync(EpisodeId, null);

            Assert.That(forReader.Select(v => (v.VotesCount, v.HasVoted)), Is.EqualTo(new (int, bool?)[] { (1, true), (0, false) }));
            Assert.That(forAnonymous.Select(v => v.HasVoted), Is.All.Null);
        }

        [Test]
        public async Task GetByCommentsAsync_WhenOpenAndNotVoted_HidesResults()
        {
            await AddVotingAsync(1, commentId: 10, configure: v => v.NormalOptions!.First().Votes = [new Vote { OwnerID = ReaderId, Value = 0 }]);

            await using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That((await service.GetByCommentsAsync([10], null))[10].Results, Is.Null, "未登入");
            Assert.That((await service.GetByCommentsAsync([10], AuthorId))[10].Results, Is.Null, "還沒投的作者");
        }

        [Test]
        public async Task GetByCommentsAsync_WhenOpenAndVoted_ReturnsResultsWithoutWinner()
        {
            await AddVotingAsync(1, commentId: 10, configure: v => v.NormalOptions!.Last().Votes =
            [
                new Vote { OwnerID = ReaderId, Value = 0 },
                new Vote { OwnerID = AuthorId, Value = 0, RevokedAt = DateTime.UtcNow }
            ]);

            await using var context = _database.CreateContext();
            var results = (await CreateService(context).GetByCommentsAsync([10], ReaderId))[10].Results;

            Assert.That(results.TotalNumber, Is.EqualTo(1));
            Assert.That(results.HiddenOptionsCount, Is.Zero);
            Assert.That(results.Options.Select(o => (o.Content, o.VotesCount, o.IsMine, o.IsWinner)),
                Is.EqualTo(new[] { ("往北走", 0, false, false), ("往南走", 1, true, false) }));
        }

        [Test]
        public async Task GetByCommentsAsync_WhenClosed_ShowsWinnerToAnonymous()
        {
            await AddVotingAsync(1, commentId: 10, configure: v =>
            {
                v.End = true;
                v.NormalOptions!.Last().Votes = [new Vote { OwnerID = ReaderId, Value = 0 }];
            });

            await using var context = _database.CreateContext();
            var results = (await CreateService(context).GetByCommentsAsync([10], null))[10].Results;

            Assert.That(results.Options.Select(o => (o.IsMine, o.IsWinner)), Is.EqualTo(new[] { (false, false), (false, true) }));
        }

        [TestCase(4, new[] { "選項1", "選項2", "選項3", "選項4" }, 0)]
        [TestCase(5, new[] { "選項5", "選項4", "選項3" }, 2)]
        public async Task GetByCommentsAsync_WithManyOptions_ListsTopThreeOnly(int count, string[] listed, int hidden)
        {
            await AddVotingAsync(1, commentId: 10, configure: v =>
            {
                v.End = true;
                v.Policy = PolicyType.Liberty;
                v.NormalOptions = [.. Enumerable.Range(1, count).Select(i => new NormalOption { Content = $"選項{i}", TotalCoins = i * 10 })];
            });

            await using var context = _database.CreateContext();
            var results = (await CreateService(context).GetByCommentsAsync([10], null))[10].Results;

            Assert.That(results.Options.Select(o => o.Content), Is.EqualTo(listed));
            Assert.That(results.HiddenOptionsCount, Is.EqualTo(hidden));
            Assert.That(results.TotalCoins, Is.EqualTo(Enumerable.Range(1, count).Sum() * 10), "總數包含沒有列出的選項");
        }

        [Test]
        public async Task GetByEpisodeAsync_WhenClosed_OmitsResults()
        {
            await AddVotingAsync(1, commentId: 10, configure: v => v.End = true);

            await using var context = _database.CreateContext();

            Assert.That((await CreateService(context).GetByEpisodeAsync(EpisodeId, null)).Single().Results, Is.Null);
        }

        /// <summary>
        /// 建立「現在」固定為 <see cref="Now"/> 的服務
        /// </summary>
        /// <param name="context">資料庫</param>
        private static VotingSummaryService CreateService(ApplicationDbContext context)
            => new(context, new FixedTimeProvider(new DateTimeOffset(Now.AddHours(-8), TimeSpan.Zero)));

        /// <summary>
        /// 新增一場一小時後截止的投票，有兩個選項
        /// </summary>
        /// <param name="id">投票 ID</param>
        /// <param name="commentId">所在的評論；章節投票為 null</param>
        /// <param name="episodeId">章節 ID</param>
        /// <param name="configure">要另外設定的欄位</param>
        private async Task AddVotingAsync(int id, int? commentId, int episodeId = EpisodeId, Action<Voting>? configure = null)
        {
            await using var context = _database.CreateContext();
            var voting = new Voting
            {
                VotingID = id,
                Title = $"投票{id}",
                EpisodeID = episodeId,
                CommentID = commentId,
                OwnerID = AuthorId,
                Limit = LimitType.Time,
                DeadLine = Now.AddHours(1),
                NormalOptions = [new NormalOption { Content = "往北走" }, new NormalOption { Content = "往南走" }],
            };
            configure?.Invoke(voting);
            context.Votings.Add(voting);
            await context.SaveChangesAsync();
        }
    }
}
