using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Models.ShareModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #294：飛輪指標（<see cref="DashboardMetrics"/> 的循環、轉換率與讀者轉作者）
    /// </summary>
    [TestFixture]
    public class DashboardMetricsTests
    {
        private const string AuthorId = "author";
        private const string OtherAuthorId = "author2";
        private const string ReaderId = "reader";
        private const string Reader2Id = "reader2";

        /// <summary>
        /// 期間終點（UTC）；除了時區測試，伺服器時區都用 UTC
        /// </summary>
        private static readonly DateTime End = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

        private static readonly DateTime WeekStart = End.AddDays(-7);

        private SqliteTestDatabase _database = null!;
        private int _optionId;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _optionId = 0;
            using var context = _database.CreateContext();
            AddUser(context, AuthorId, 1);
            AddUser(context, OtherAuthorId, 2);
            AddUser(context, ReaderId, 3);
            AddUser(context, Reader2Id, 4);
            context.Novels.AddRange(
                new Novel { NovelID = 1, Title = "作品一", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) },
                new Novel { NovelID = 2, Title = "作品二", Introduction = "介紹介紹", ProfileID = OtherAuthorId, CreateTime = new DateTime(2026, 1, 1) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenNextEpisodePublishedAfterVotingEnded_CountsOneLoop()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId, Reader2Id]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var loops = await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(loops, Has.Count.EqualTo(1));
            Assert.That(loops[0].VotingId, Is.EqualTo(1));
            Assert.That(loops[0].NextEpisodeId, Is.EqualTo(2));
            Assert.That(loops[0].VoterIds, Is.EquivalentTo(new[] { ReaderId, Reader2Id }));
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenVotingHasNoVotes_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: []);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenOnlyRevokedVotes_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId], revoked: true);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenNextEpisodePublishedBeforeVotingEnded_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(3), voterIds: [ReaderId]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenVotingIsStillOpen_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenTimedVotingPassedDeadLineWithoutPageOpened_CountsLoop()
        {
            var taipei = FixedTimeProvider.Taiwan;
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                // 期限是台灣時間 20:00（UTC 12:00），沒人打開章節頁，所以 End 還是 false
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId], deadLine: WeekStart.AddDays(2).AddHours(20));
                // 下一集在 UTC 13:00 發布；若把期限誤當成 UTC 20:00 就不會算
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2).AddHours(13), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var loops = await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, taipei);

            Assert.That(loops, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenCountLimitedVotingEnded_UsesLastVoteTime()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                // 最後一票（達到上限）在第 1 天，但第 3 天才有人打開頁面寫入 EndedAt
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(3), voterIds: [ReaderId],
                    votedAt: WeekStart.AddDays(1), limit: LimitType.Number);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var loops = await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(loops, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenMarkedVotingBelongsToAnotherNovel_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                // 另一部作品的章節標記了作品一的投票
                AddEpisode(context, 2, novelId: 2, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenEpisodeIsNotMarked_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                // 上一集的投票已經結束，但作者選了「不是依投票寫成」
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenEpisodeIsMarked_UsesMarkedVotingInsteadOfPreviousEpisode()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-5));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                // 上一集沒有投票，但作者標記了依第一集的投票寫成
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(-4));
                AddEpisode(context, 3, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var loops = await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(loops.Select(l => (l.VotingId, l.NextEpisodeId)), Is.EqualTo(new[] { (1, 3) }));
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenPreviousEpisodeHasTwoVotings_UsesMarkedVoting()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                AddVoting(context, 2, episodeId: 1, endedAt: WeekStart.AddDays(1).AddHours(1), voterIds: [Reader2Id]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var loops = await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(loops, Has.Count.EqualTo(1));
            Assert.That(loops[0].VotingId, Is.EqualTo(1), "用作者標記的那場，不是最晚結束的");
        }

        [Test]
        public async Task GetCompletedLoopsAsync_WhenNextEpisodeIsDeletedOrOutsideWindow_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(-9), voterIds: [ReaderId]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(-1), basedOnVotingId: 1);
                AddEpisode(context, 3, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1, deleted: true);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            Assert.That(await DashboardMetrics.GetCompletedLoopsAsync(query, WeekStart, End, TimeZoneInfo.Utc), Is.Empty);
        }

        [Test]
        public async Task CountReadToVoteAsync_WithReadersOfOpenVoting_CountsVotersAmongThem()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-1));
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId]);
                AddRead(context, ReaderId, 1, reachedEndAt: WeekStart.AddDays(1));
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(2));
                // 作者自己讀到結尾不算
                AddRead(context, AuthorId, 1, reachedEndAt: WeekStart.AddDays(2));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(1, 2)));
            Assert.That(ratio.Percent, Is.EqualTo(50m));
        }

        // 私人房間裡的閱讀另存一筆，不算進營運統計（Issue #488）
        [Test]
        public async Task CountReadToVoteAsync_WithReadsInPrivateNovels_IgnoresThem()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-1));
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId]);
                AddRead(context, ReaderId, 1, reachedEndAt: WeekStart.AddDays(1), isPrivate: true);
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(1), isPrivate: true);
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(2));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 1)));
        }

        [Test]
        public async Task CountReturnAfterVoteAsync_WithReadsInPrivateNovels_IgnoresThem()
        {
            var cohortStart = End.AddDays(-14);
            var nextPublishedAt = cohortStart.AddDays(2);
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: cohortStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: cohortStart.AddDays(1), voterIds: [ReaderId, Reader2Id]);
                AddEpisode(context, 2, novelId: 1, publishAt: nextPublishedAt, basedOnVotingId: 1);
                AddRead(context, ReaderId, 2, firstReadAt: nextPublishedAt.AddDays(1), isPrivate: true);
                // 同一章兩種紀錄都有時，只看公開的那一筆：太晚才讀，不算回訪
                AddRead(context, Reader2Id, 2, firstReadAt: nextPublishedAt.AddDays(1), isPrivate: true);
                AddRead(context, Reader2Id, 2, firstReadAt: nextPublishedAt.AddDays(8));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReturnAfterVoteAsync(query, cohortStart, End.AddDays(-7), TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 2)));
        }

        [Test]
        public async Task CountReaderToCreatorsAsync_WithReadsInPrivateNovels_IgnoresThem()
        {
            var monthStart = End.AddDays(-30);
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: monthStart.AddDays(-10));
                AddRead(context, ReaderId, 1, firstReadAt: monthStart.AddDays(1), isPrivate: true);
                context.Novels.Add(new Novel { NovelID = 3, Title = "讀者的作品", Introduction = "介紹介紹", ProfileID = ReaderId, CreateTime = monthStart.AddDays(2) });
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReaderToCreatorsAsync(query, monthStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 1)));
        }

        [Test]
        public async Task CountReadToVoteAsync_WhenVotingEndedBeforeReading_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(2));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 0)));
            Assert.That(ratio.Percent, Is.Null, "分母為 0 時沒有比例");
        }

        [Test]
        public async Task CountReadToVoteAsync_WhenVotingCreatedAfterReading_CountsOnlyLaterReaders()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-1));
                // 章節發布後才加上投票；先讀完的讀者後來也回來投了票
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId, Reader2Id], createdAt: WeekStart.AddDays(2));
                AddRead(context, ReaderId, 1, reachedEndAt: WeekStart.AddDays(1));
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(3));
                AddRead(context, OtherAuthorId, 1, reachedEndAt: WeekStart.AddDays(3));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(1, 2)));
        }

        [Test]
        public async Task CountReadToVoteAsync_WhenTimedVotingPassedDeadLineWithoutPageOpened_DoesNotCount()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                // 期限已過，但沒人打開章節頁，End 還是 false
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [ReaderId], deadLine: WeekStart.AddDays(1));
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(2));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 0)));
        }

        [Test]
        public async Task CountReadToVoteAsync_WithServerTimeZone_ComparesReadTimeAsUtc()
        {
            var taipei = FixedTimeProvider.Taiwan;
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                // 投票在 UTC 12:00 結束，等於台灣時間 20:00
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(2).AddHours(12), voterIds: [ReaderId]);
                // 台灣時間 19:00 讀到結尾（UTC 11:00），投票還開著
                AddRead(context, ReaderId, 1, reachedEndAt: WeekStart.AddDays(2).AddHours(19));
                // 台灣時間 21:00 讀到結尾（UTC 13:00），投票已經結束；若誤當成 UTC 就會算進去
                AddRead(context, Reader2Id, 1, reachedEndAt: WeekStart.AddDays(2).AddHours(21));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReadToVoteAsync(query, WeekStart, End, taipei);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(1, 1)));
        }

        [Test]
        public async Task CountReturnAfterVoteAsync_WithVotersReadingNextEpisode_CountsWithinReturnDays()
        {
            var cohortStart = End.AddDays(-14);
            var cohortEnd = End.AddDays(-7);
            var nextPublishedAt = cohortStart.AddDays(2);
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: cohortStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: cohortStart.AddDays(1), voterIds: [ReaderId, Reader2Id, AuthorId]);
                AddEpisode(context, 2, novelId: 1, publishAt: nextPublishedAt, basedOnVotingId: 1);
                AddRead(context, ReaderId, 2, firstReadAt: nextPublishedAt.AddDays(6));
                // 超過 7 天才回來讀，不算回訪
                AddRead(context, Reader2Id, 2, firstReadAt: nextPublishedAt.AddDays(8));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReturnAfterVoteAsync(query, cohortStart, cohortEnd, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(1, 2)), "作者自己投的票不算進分母");
        }

        [Test]
        public async Task CountReturnAfterVoteAsync_WithoutLoops_ReturnsZeroDenominator()
        {
            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReturnAfterVoteAsync(query, WeekStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio.Denominator, Is.Zero);
            Assert.That(ratio.Percent, Is.Null);
        }

        [Test]
        public async Task CountVotingEpisodesAsync_WithPublishedEpisodes_CountsOnesWithVoting()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(1));
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: []);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2));
                AddEpisode(context, 3, novelId: 1, publishAt: WeekStart.AddDays(3), deleted: true);
                // 排定在期間之後發布
                AddEpisode(context, 4, novelId: 1, publishAt: End.AddDays(1));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountVotingEpisodesAsync(query, WeekStart, End);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(1, 2)));
        }

        [Test]
        public async Task CountVotingEpisodesAsync_WithoutEpisodes_ReturnsNullPercent()
        {
            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountVotingEpisodesAsync(query, WeekStart, End);

            Assert.That(ratio.Percent, Is.Null);
        }

        [Test]
        public async Task CountReaderToCreatorsAsync_WithNewCreators_CountsOnesWhoReadOrVotedBefore()
        {
            var monthStart = End.AddDays(-30);
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: monthStart.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: null, voterIds: [Reader2Id], votedAt: monthStart.AddDays(-5));
                // 讀者：先讀過章節，再發布第一部作品
                AddRead(context, ReaderId, 1, firstReadAt: monthStart.AddDays(1));
                context.Novels.Add(new Novel { NovelID = 3, Title = "讀者的作品", Introduction = "介紹介紹", ProfileID = ReaderId, CreateTime = monthStart.AddDays(2) });
                // 讀者二：投過票再發布
                context.Novels.Add(new Novel { NovelID = 4, Title = "讀者二的作品", Introduction = "介紹介紹", ProfileID = Reader2Id, CreateTime = monthStart.AddDays(3) });
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReaderToCreatorsAsync(query, monthStart, End, TimeZoneInfo.Utc);

            // 兩位作者的第一部作品都在一月，不是新作者
            Assert.That(ratio, Is.EqualTo(new MetricRatio(2, 2)));
        }

        [Test]
        public async Task CountReaderToCreatorsAsync_WhenReadingOnlyAfterFirstWork_DoesNotCount()
        {
            var monthStart = End.AddDays(-30);
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: monthStart.AddDays(-10));
                context.Novels.Add(new Novel { NovelID = 3, Title = "讀者的作品", Introduction = "介紹介紹", ProfileID = ReaderId, CreateTime = monthStart.AddDays(2) });
                AddRead(context, ReaderId, 1, firstReadAt: monthStart.AddDays(5));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var ratio = await DashboardMetrics.CountReaderToCreatorsAsync(query, monthStart, End, TimeZoneInfo.Utc);

            Assert.That(ratio, Is.EqualTo(new MetricRatio(0, 1)));
        }

        [Test]
        public async Task CalculateAsync_WithLoopsAndReads_FillsAllMetrics()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: WeekStart.AddDays(-3));
                AddVoting(context, 1, episodeId: 1, endedAt: WeekStart.AddDays(1), voterIds: [ReaderId]);
                AddEpisode(context, 2, novelId: 1, publishAt: WeekStart.AddDays(2), basedOnVotingId: 1);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var snapshot = await FlywheelSnapshot.CalculateAsync(query, End, End, TimeZoneInfo.Utc);

            Assert.That(snapshot.CompletedLoops, Is.EqualTo(1));
            Assert.That(snapshot.VotingEpisodes, Is.EqualTo(new MetricRatio(0, 1)));
        }

        /// <summary>
        /// 新增帳號與個人資料
        /// </summary>
        [Test]
        public async Task CountSharesAsync_WithSharesAndVisits_CountsDistinctVisitorsInWindow()
        {
            using (var context = _database.CreateContext())
            {
                context.ShareEvents.AddRange(
                    NewShare(WeekStart.AddDays(1)),
                    NewShare(WeekStart.AddDays(2)),
                    NewShare(WeekStart.AddDays(-1)));
                context.ShareVisits.AddRange(
                    // 同一位未登入訪客看了兩份內容，只算一位
                    NewVisit("visitor-a", ShareContentType.Episode, 1, isMember: false, WeekStart.AddDays(1)),
                    NewVisit("visitor-a", ShareContentType.Novel, 1, isMember: false, WeekStart.AddDays(2)),
                    NewVisit("member-b", ShareContentType.Episode, 1, isMember: true, WeekStart.AddDays(3)),
                    // 期間外
                    NewVisit("visitor-c", ShareContentType.Episode, 1, isMember: false, WeekStart.AddDays(-2)),
                    NewVisit("visitor-d", ShareContentType.Episode, 1, isMember: false, End));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var counts = await DashboardMetrics.CountSharesAsync(query, WeekStart, End);

            Assert.That(counts.Shares, Is.EqualTo(2));
            Assert.That(counts.Visitors, Is.EqualTo(2));
            Assert.That(counts.AnonymousVisitors, Is.EqualTo(1));
            Assert.That(counts.VisitorsPerShare, Is.EqualTo(1m));
        }

        [Test]
        public async Task CountSharesAsync_WhenNoShares_VisitorsPerShareIsNull()
        {
            using var query = _database.CreateContext();

            var counts = await DashboardMetrics.CountSharesAsync(query, WeekStart, End);

            Assert.That(counts, Is.EqualTo(new ShareCounts(0, 0, 0)));
            Assert.That(counts.VisitorsPerShare, Is.Null);
        }

        /// <summary>
        /// 建立一筆分享紀錄（章節 1、複製連結）
        /// </summary>
        /// <param name="sharedAt">分享的時間（UTC）</param>
        /// <returns>分享紀錄</returns>
        private static ShareEvent NewShare(DateTime sharedAt) => new()
        {
            ContentType = ShareContentType.Episode,
            ContentId = 1,
            Method = ShareMethod.CopyLink,
            SharedAt = sharedAt,
        };

        /// <summary>
        /// 建立一筆從分享連結進來的紀錄
        /// </summary>
        /// <param name="visitor">訪客雜湊</param>
        /// <param name="contentType">內容類型</param>
        /// <param name="contentId">內容 ID</param>
        /// <param name="isMember">是否已登入</param>
        /// <param name="visitedAt">進來的時間（UTC）</param>
        /// <returns>造訪紀錄</returns>
        private static ShareVisit NewVisit(string visitor, ShareContentType contentType, int contentId, bool isMember, DateTime visitedAt) => new()
        {
            ContentType = contentType,
            ContentId = contentId,
            VisitorHash = visitor,
            IsMember = isMember,
            VisitedAt = visitedAt,
        };

        private static void AddUser(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }

        /// <summary>
        /// 新增章節；發布時間與更新時間相同
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId, DateTime publishAt, int? basedOnVotingId = null, bool deleted = false)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                Title = $"第 {id} 集",
                Content = "內容",
                NovelID = novelId,
                OwnerID = novelId == 1 ? AuthorId : OtherAuthorId,
                PublishAt = publishAt,
                UpdateTime = publishAt,
                BasedOnVotingID = basedOnVotingId,
                IsDeleted = deleted,
            });
        }

        /// <summary>
        /// 新增投票（一個選項）與投票者的票；有結束時間就視為已結束。
        /// 預設是沒有期限的限時投票，結束時間直接取 <paramref name="endedAt"/>
        /// </summary>
        /// <param name="deadLine">限時投票的期限（伺服器時間）；有期限時，結束時間以期限為準</param>
        /// <param name="limit">投票的結束條件</param>
        /// <param name="createdAt">建立投票的時間（伺服器時間）；沒有指定時早於所有章節</param>
        private void AddVoting(
            ApplicationDbContext context,
            int id,
            int episodeId,
            DateTime? endedAt,
            string[] voterIds,
            bool revoked = false,
            DateTime? votedAt = null,
            DateTime? deadLine = null,
            LimitType limit = LimitType.Time,
            DateTime? createdAt = null)
        {
            var option = new NormalOption { NormalOptionID = ++_optionId, Content = "選項", VotingID = id };
            context.Votings.Add(new Voting
            {
                VotingID = id,
                Title = "下一步",
                EpisodeID = episodeId,
                CreateTime = createdAt ?? new DateTime(2026, 1, 1),
                Policy = PolicyType.Equality,
                Limit = limit,
                DeadLine = deadLine,
                End = endedAt != null,
                EndedAt = endedAt,
                NormalOptions = [option],
            });

            foreach (var voterId in voterIds)
            {
                context.Votes.Add(new Vote
                {
                    OwnerID = voterId,
                    NormalOptionID = option.NormalOptionID,
                    Value = 1,
                    CreatedAt = votedAt,
                    RevokedAt = revoked ? End.AddDays(-1) : null,
                });
            }
        }

        /// <summary>
        /// 新增閱讀紀錄；有讀到結尾的時間就視為讀完
        /// </summary>
        private static void AddRead(ApplicationDbContext context, string profileId, int episodeId, DateTime? reachedEndAt = null, DateTime? firstReadAt = null, bool isPrivate = false)
        {
            var first = firstReadAt ?? reachedEndAt!.Value;
            context.EpisodeReads.Add(new EpisodeRead
            {
                ProfileId = profileId,
                EpisodeId = episodeId,
                IsPrivate = isPrivate,
                FirstReadAt = first,
                LastReadAt = reachedEndAt ?? first,
                ReachedEnd = reachedEndAt != null,
                ReachedEndAt = reachedEndAt,
            });
        }
    }
}
