using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Models.ViewModels.Profiles;
using Involver.Services;
using Involver.Services.NotificationSetterService;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #299：讀者的「我的參與」（<see cref="ProfileParticipationService"/>）：投過的投票、結果與寫進的下一集
    /// </summary>
    [TestFixture]
    public class ProfileParticipationServiceTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const string OtherId = "other";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { AuthorId, ReaderId, OtherId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
            }

            var past = DateTime.UtcNow.AddDays(-10);
            context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) });
            context.Novels.Add(new Novel { NovelID = 2, Title = "刪除的作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1), IsDeleted = true });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 1, Title = "開端", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = past, UpdateTime = past },
                // 已刪除的章節不算集數
                new Episode { EpisodeID = 2, Title = "刪掉的一集", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = past, UpdateTime = past, IsDeleted = true },
                new Episode { EpisodeID = 3, Title = "岔路", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = past, UpdateTime = past },
                new Episode { EpisodeID = 4, Title = "向左之後", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = past, UpdateTime = past },
                new Episode { EpisodeID = 5, Title = "刪除作品的章節", Content = "內容", NovelID = 2, OwnerID = AuthorId, PublishAt = past, UpdateTime = past });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public void ResolveOutcome_WhenEndedAndMineLeads_ReturnsChosen()
        {
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Equality, ended: true, 1, [Tally(1, 3), Tally(2, 1)]);

            Assert.That(result.Outcome, Is.EqualTo(ParticipationOutcome.Chosen));
            Assert.That(result.Standing, Is.Null);
        }

        [Test]
        public void ResolveOutcome_WhenEndedAndOtherLeads_ReturnsOtherPossibility()
        {
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Equality, ended: true, 2, [Tally(1, 3), Tally(2, 1)]);

            Assert.That(result.Outcome, Is.EqualTo(ParticipationOutcome.OtherPossibility));
        }

        [Test]
        public void ResolveOutcome_WhenEndedAndTied_ReturnsTied()
        {
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Equality, ended: true, 2, [Tally(1, 2, 20), Tally(2, 2, 20)]);

            Assert.That(result.Outcome, Is.EqualTo(ParticipationOutcome.Tied));
        }

        [Test]
        public void ResolveOutcome_WhenLibertyInProgressAndBehind_ReturnsCoinGap()
        {
            // 自由模式比 In 幣：自己的選項票數比較多，但 In 幣還差 70
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Liberty, ended: false, 1, [Tally(1, 3, 30), Tally(2, 1, 100)]);

            Assert.That(result.Outcome, Is.EqualTo(ParticipationOutcome.InProgress));
            Assert.That(result.Standing, Is.EqualTo(ParticipationStanding.Behind));
            Assert.That(result.Gap, Is.EqualTo(70m));
        }

        [Test]
        public void ResolveOutcome_WhenEqualityInProgressAndMost_ReturnsMost()
        {
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Equality, ended: false, 1, [Tally(1, 3, 30), Tally(2, 1, 100)]);

            Assert.That(result.Standing, Is.EqualTo(ParticipationStanding.Most));
        }

        [Test]
        public void ResolveOutcome_WhenInProgressAndEven_ReturnsEven()
        {
            var result = ProfileParticipationService.ResolveOutcome(PolicyType.Equality, ended: false, 1, [Tally(1, 2), Tally(2, 2)]);

            Assert.That(result.Standing, Is.EqualTo(ParticipationStanding.Even));
            Assert.That(result.Gap, Is.Zero);
        }

        [Test]
        public async Task GetVotesAsync_WhenChosenAndNextEpisodeMarked_LinksWrittenEpisode()
        {
            // 投票在第 2 集（已刪除的章節不算），作者把第 3 集標記為依這場投票寫成
            AddVoting(1, episodeId: 3, end: true, ("向左走", [(ReaderId, 10m), (OtherId, 0m)]), ("向右走", [(AuthorId, 0m)]));
            MarkBasedOn(episodeId: 4, votingId: 1);

            await using var context = _database.CreateContext();
            var rows = await new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1);

            var row = rows.Single();
            Assert.That(row.NovelTitle, Is.EqualTo("作品"));
            Assert.That(row.EpisodeNumber, Is.EqualTo(2));
            Assert.That(row.OptionContent, Is.EqualTo("向左走"));
            Assert.That(row.Coins, Is.EqualTo(10m));
            Assert.That(row.Outcome, Is.EqualTo(ParticipationOutcome.Chosen));
            Assert.That(row.Trail.Select(s => (s.Text, s.Url)), Is.EqualTo(new[] { ("寫進了第 3 集", "/Episodes/Details?id=4") }));
        }

        [Test]
        public async Task GetVotesAsync_WhenNotChosen_ShowsWhereTheStoryContinues()
        {
            AddVoting(1, episodeId: 3, end: true, ("向左走", [(AuthorId, 0m), (OtherId, 0m)]), ("向右走", [(ReaderId, 0m)]));
            MarkBasedOn(episodeId: 4, votingId: 1);

            await using var context = _database.CreateContext();
            var row = (await new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1)).Single();

            Assert.That(row.Outcome, Is.EqualTo(ParticipationOutcome.OtherPossibility));
            Assert.That(row.Trail.Select(s => s.Text), Is.EqualTo(new[] { "故事接在第 3 集" }));
        }

        [Test]
        public async Task GetVotesAsync_WhenChosenWithoutNextEpisode_HasNoTrail()
        {
            AddVoting(2, episodeId: 1, end: true, ("留下", [(ReaderId, 0m)]), ("離開", []));

            await using var context = _database.CreateContext();
            var row = (await new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1)).Single();

            Assert.That(row.Outcome, Is.EqualTo(ParticipationOutcome.Chosen));
            Assert.That(row.Trail, Is.Empty);
        }

        [Test]
        public async Task GetVotesAsync_WhenVoteRevokedOrNovelDeleted_Excluded()
        {
            AddVoting(1, episodeId: 3, end: false, ("向左走", [(ReaderId, 0m)]), ("向右走", []));
            AddVoting(2, episodeId: 5, end: false, ("留下", [(ReaderId, 0m)]), ("離開", []));
            AddVoting(3, episodeId: 1, end: false, ("留下", [(ReaderId, 0m)]), ("離開", []));
            await using (var context = _database.CreateContext())
            {
                var revoked = context.Votes.Single(v => v.NormalOption!.VotingID == 3);
                revoked.RevokedAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
            }

            await using var query = _database.CreateContext();
            var rows = await new ProfileParticipationService(query, new CoreReaderService(query, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1);

            Assert.That(rows.Select(r => r.VotingId), Is.EqualTo(new[] { 1 }));
            Assert.That(rows[0].Outcome, Is.EqualTo(ParticipationOutcome.InProgress));
            Assert.That(rows[0].Standing, Is.EqualTo(ParticipationStanding.Most));
        }

        [Test]
        public async Task GetVotesAsync_OnlyReturnsOwnVotes()
        {
            AddVoting(1, episodeId: 3, end: true, ("向左走", [(OtherId, 0m)]), ("向右走", [(AuthorId, 0m)]));

            await using var context = _database.CreateContext();
            var rows = await new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1);

            Assert.That(rows, Is.Empty);
        }

        /// <summary>
        /// 作者標記這一集依哪場投票寫成（#350）
        /// </summary>
        [Test]
        public async Task GetVotesAsync_WhenMainLineCitesChosenResult_AddsCitationStep()
        {
            // 作品 1 是系列的正典支線，主線第 2 章（章節 12）引用了投票 1 的結果
            AddVoting(1, episodeId: 3, end: true, ("向左走", [(ReaderId, 10m)]), ("向右走", [(OtherId, 0m)]));
            MarkBasedOn(episodeId: 4, votingId: 1);
            AddMainLineCitation(votingId: 1, novelId: null);

            await using var context = _database.CreateContext();
            var service = new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>()));
            var mine = (await service.GetVotesAsync(ReaderId, 1)).Single();
            var other = (await service.GetVotesAsync(OtherId, 1)).Single();

            Assert.That(mine.Trail.Select(s => (s.Text, s.Url)), Is.EqualTo(new[]
            {
                ("寫進了支線第 3 集", "/Episodes/Details?id=4"),
                ("主線第 2 章引用了這個結果", "/Episodes/Details?id=12"),
            }));
            Assert.That(other.Trail.Select(s => s.Text), Is.EqualTo(new[] { "故事接在第 3 集" }), "沒被選中的選項不接引用");
        }

        [Test]
        public async Task GetVotesAsync_WhenMainLineCitesWholeSideStory_AddsCitationStep()
        {
            AddVoting(1, episodeId: 3, end: true, ("向左走", [(ReaderId, 0m)]), ("向右走", []));
            AddMainLineCitation(votingId: null, novelId: 1);

            await using var context = _database.CreateContext();
            var row = (await new ProfileParticipationService(context, new CoreReaderService(context, Substitute.For<INotificationSetter>())).GetVotesAsync(ReaderId, 1)).Single();

            Assert.That(row.Trail.Select(s => s.Text), Is.EqualTo(new[] { "主線第 2 章引用了這個結果" }));
        }

        /// <summary>
        /// 把作品 1 放進系列當正典支線，新增主線（章節 11、12），由章節 12 引用投票或整條支線
        /// </summary>
        private void AddMainLineCitation(int? votingId, int? novelId)
        {
            using var context = _database.CreateContext();
            var series = new Series { ProfileId = AuthorId, Title = "系列", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.Add(series);
            context.SaveChanges();
            var side = context.Novels.Find(1)!;
            side.SeriesId = series.SeriesId;
            side.SeriesRole = NovelSeriesRole.CanonSideStory;
            var past = DateTime.UtcNow.AddDays(-1);
            context.Novels.Add(new Novel { NovelID = 3, Title = "主線", Introduction = "介紹介紹", ProfileID = AuthorId, SeriesId = series.SeriesId, SeriesRole = NovelSeriesRole.MainLine });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 11, Title = "主線一", Content = "內容", NovelID = 3, OwnerID = AuthorId, PublishAt = past, UpdateTime = past },
                new Episode { EpisodeID = 12, Title = "主線二", Content = "內容", NovelID = 3, OwnerID = AuthorId, PublishAt = past, UpdateTime = past });
            context.EpisodeCitations.Add(new EpisodeCitation { EpisodeId = 12, VotingId = votingId, NovelId = novelId, CreatedAt = DateTime.UtcNow });
            context.SaveChanges();
        }

        private void MarkBasedOn(int episodeId, int votingId)
        {
            using var context = _database.CreateContext();
            context.Episodes.Find(episodeId)!.BasedOnVotingID = votingId;
            context.SaveChanges();
        }

        /// <summary>
        /// 一個選項的得票
        /// </summary>
        private static OptionTally Tally(int id, int votes, decimal coins = 0) => new(id, $"選項{id}", votes, coins);

        /// <summary>
        /// 新增一場投票：每個選項列出投給它的人與投入的 In 幣，選項的 In 幣與投票的總數一起算好
        /// </summary>
        private void AddVoting(int votingId, int episodeId, bool end, params (string Content, (string OwnerId, decimal Value)[] Votes)[] options)
        {
            using var context = _database.CreateContext();
            var voting = new Voting
            {
                VotingID = votingId,
                Title = $"投票{votingId}",
                EpisodeID = episodeId,
                End = end,
                CreateTime = DateTime.Now,
                Policy = PolicyType.Equality,
                NormalOptions = new List<NormalOption>(),
                TotalNumber = options.Sum(o => o.Votes.Length),
                TotalCoins = (int)options.Sum(o => o.Votes.Sum(v => v.Value)),
            };
            foreach (var (content, votes) in options)
            {
                voting.NormalOptions.Add(new NormalOption
                {
                    Content = content,
                    TotalCoins = votes.Sum(v => v.Value),
                    Votes = votes.Select(v => new Vote { OwnerID = v.OwnerId, Value = v.Value, CreatedAt = DateTime.UtcNow }).ToList(),
                });
            }

            context.Votings.Add(voting);
            context.SaveChanges();
        }
    }
}
