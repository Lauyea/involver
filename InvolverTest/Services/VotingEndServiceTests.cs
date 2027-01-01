using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #295：結束投票（<see cref="VotingEndService"/>）與投票結果的通知
    /// </summary>
    [TestFixture]
    public class VotingEndServiceTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const string Reader2Id = "reader2";
        private const string Reader3Id = "reader3";
        private const int VotingId = 1;

        /// <summary>
        /// 現在時間（UTC）
        /// </summary>
        private static readonly DateTime Now = new(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// 和正式環境一樣比 UTC 快 8 小時的伺服器時區（不依賴作業系統的時區資料）
        /// </summary>
        private static readonly TimeZoneInfo Taipei = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { AuthorId, ReaderId, Reader2Id, Reader3Id })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
            }

            context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 1, Title = "第一集", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = Now.AddDays(-20), UpdateTime = new DateTime(2026, 11, 1) },
                new Episode { EpisodeID = 2, Title = "第二集", Content = "內容", NovelID = 1, OwnerID = AuthorId, PublishAt = Now.AddDays(-10), UpdateTime = new DateTime(2026, 11, 1) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task EndDueAsync_WhenOneAuthorHasManyDueVotings_AlsoEndsOtherAuthors()
        {
            const int otherVotingId = 1000;
            await using (var seed = _database.CreateContext())
            {
                seed.Novels.Add(new Novel { NovelID = 2, Title = "另一部", Introduction = "介紹介紹", ProfileID = ReaderId, CreateTime = new DateTime(2026, 1, 1) });
                seed.Episodes.Add(new Episode { EpisodeID = 3, Title = "第一集", Content = "內容", NovelID = 2, OwnerID = ReaderId, PublishAt = Now.AddDays(-10), UpdateTime = new DateTime(2026, 11, 1) });
                seed.Votings.AddRange(Enumerable.Range(1, VotingEndService.AuthorBatchSize + 5).Select(id => NewDueVoting(id, 1, AuthorId)));
                seed.Votings.Add(NewDueVoting(otherVotingId, 3, ReaderId));
                await seed.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var first = await CreateService(context).EndDueAsync(Now);
            var isOtherEnded = await context.Votings.Where(v => v.VotingID == otherVotingId).Select(v => v.End).SingleAsync();
            var second = await CreateService(context).EndDueAsync(Now);

            Assert.That(first, Is.EqualTo(VotingEndService.AuthorBatchSize + 1));
            Assert.That(isOtherEnded, Is.True);
            Assert.That(second, Is.EqualTo(5));

            static Voting NewDueVoting(int id, int episodeId, string ownerId) => new()
            {
                VotingID = id,
                Title = "投票",
                EpisodeID = episodeId,
                OwnerID = ownerId,
                Limit = LimitType.Time,
                DeadLine = new DateTime(2026, 12, 8, 9, 0, 0),
            };
        }

        [Test]
        public async Task EndIfDueAsync_WhenDeadlineNotPassed_DoesNotEnd()
        {
            // 期限是台灣時間 10:01，也就是 UTC 02:01，還沒到
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 10, 1, 0), votes: [(ReaderId, 0)]);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.False);
            var voting = await context.Votings.AsNoTracking().SingleAsync();
            Assert.That(voting.End, Is.False);
            Assert.That(voting.EndedAt, Is.Null);
            Assert.That(await context.Notifications.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task EndIfDueAsync_WhenDeadlinePassedInServerTime_EndsAtDeadlineInUtc()
        {
            // 期限是台灣時間 09:30，也就是 UTC 01:30，已經過了；用伺服器時間直接和 UTC 比較的話會以為還有 8 小時
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 30, 0), votes: [(ReaderId, 0)]);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            var voting = await context.Votings.AsNoTracking().SingleAsync();
            Assert.That(voting.End, Is.True);
            Assert.That(voting.EndedAt, Is.EqualTo(new DateTime(2026, 12, 8, 1, 30, 0)));
        }

        [Test]
        public async Task EndIfDueAsync_WhenCalledTwice_NotifiesOnlyOnce()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0), (Reader2Id, 1)]);

            await using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).EndIfDueAsync(VotingId, Now), Is.True);
            }

            await using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).EndIfDueAsync(VotingId, Now.AddMinutes(10)), Is.False);
            }

            await using var query = _database.CreateContext();
            var recipients = await query.Notifications.Select(n => n.ProfileID).ToListAsync();
            Assert.That(recipients, Is.EquivalentTo(new[] { ReaderId, Reader2Id }));
        }

        [Test]
        public async Task TryEndAsync_WhenEndedFromTwoPlacesAtOnce_NotifiesOnlyOnce()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0)]);

            // 章節頁與排程各自用自己的 DbContext 讀到「還沒結束」，再同時結束
            await using var page = _database.CreateContext();
            await using var routine = _database.CreateContext();
            var pageResult = await CreateService(page).TryEndAsync(VotingId, Now, Now);
            var routineResult = await CreateService(routine).TryEndAsync(VotingId, Now, Now);

            Assert.That(new[] { pageResult, routineResult }.Count(r => r), Is.EqualTo(1));
            await using var query = _database.CreateContext();
            Assert.That(await query.Notifications.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task EndIfDueAsync_WhenNumberLimitReached_EndsAtLastVote()
        {
            var lastVoteAt = Now.AddMinutes(-5);
            await AddVotingAsync(LimitType.Number, numberLimit: 2, votes: [(ReaderId, 0), (Reader2Id, 1)], votedAt: lastVoteAt);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            var voting = await context.Votings.AsNoTracking().SingleAsync();
            Assert.That(voting.EndedAt, Is.EqualTo(lastVoteAt));
        }

        [Test]
        public async Task EndIfDueAsync_WhenNumberLimitNotReached_DoesNotEnd()
        {
            await AddVotingAsync(LimitType.Number, numberLimit: 3, votes: [(ReaderId, 0), (Reader2Id, 1)]);

            await using var context = _database.CreateContext();
            Assert.That(await CreateService(context).EndIfDueAsync(VotingId, Now), Is.False);
        }

        [Test]
        public async Task EndIfDueAsync_WhenCoinLimitReached_Ends()
        {
            await AddVotingAsync(LimitType.Value, coinLimit: 20, votes: [(ReaderId, 0), (Reader2Id, 1)], voteValue: 10);

            await using var context = _database.CreateContext();
            Assert.That(await CreateService(context).EndIfDueAsync(VotingId, Now), Is.True);
        }

        [Test]
        public async Task EndIfDueAsync_WhenDeadlineMoreThanThreeDaysAgo_EndsWithoutNotifying()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 1, 9, 0, 0), votes: [(ReaderId, 0)]);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            Assert.That((await context.Votings.AsNoTracking().SingleAsync()).End, Is.True);
            Assert.That(await context.Notifications.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task EndIfDueAsync_WhenVotingEnds_TellsEachVoterWhetherTheirOptionWon()
        {
            // 選項 0 三票被選中，選項 1 一票；作者的票照算，但不通知作者
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0),
                votes: [(ReaderId, 0), (Reader2Id, 0), (Reader3Id, 1), (AuthorId, 0)]);

            await using var context = _database.CreateContext();
            await CreateService(context).EndIfDueAsync(VotingId, Now);

            var notifications = await context.Notifications.AsNoTracking().ToDictionaryAsync(n => n.ProfileID);
            Assert.That(notifications.Keys, Is.EquivalentTo(new[] { ReaderId, Reader2Id, Reader3Id }));
            Assert.That(notifications[ReaderId].Type, Is.EqualTo(NotificationType.VotingResult));
            Assert.That(notifications[ReaderId].Title, Is.EqualTo("你在《作品》第 2 集投的「向左走」被選中了"));
            Assert.That(notifications[Reader3Id].Title, Is.EqualTo("你在《作品》第 2 集投的「向右走」成了另一種可能"));
            Assert.That(notifications[ReaderId].Excerpt, Is.EqualTo("《下一步》選中的是「向左走」"));
            Assert.That(notifications[ReaderId].Url, Is.EqualTo($"/Episodes/Details?id=2#voting-{VotingId}"));
        }

        [Test]
        public async Task EndIfDueAsync_InPrivateNovel_NotifiesOnlyVotersWhoAreStillMembers()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0), (Reader2Id, 1)]);
            await using (var setup = _database.CreateContext())
            {
                (await setup.Novels.SingleAsync()).Visibility = NovelVisibility.MembersOnly;
                setup.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = ReaderId, JoinedAt = Now });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            Assert.That(await context.Notifications.Select(n => n.ProfileID).ToListAsync(), Is.EqualTo(new[] { ReaderId }));
        }

        [Test]
        public async Task EndIfDueAsync_WhenNovelBlocked_EndsWithoutNotifying()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0)]);
            await using (var setup = _database.CreateContext())
            {
                (await setup.Novels.SingleAsync()).Block = true;
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            Assert.That(await context.Notifications.CountAsync(), Is.Zero);
        }

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public async Task EndIfDueAsync_OnCommentVoting_NotifiesOnlyWhenCommentIsNotBlocked(bool isBlocked, int expectedNotifications)
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0)]);
            await using (var setup = _database.CreateContext())
            {
                var voting = await setup.Votings.SingleAsync();
                voting.Comment = new Comment { Content = "第一回合", ProfileID = AuthorId, EpisodeID = voting.EpisodeID, Block = isBlocked };
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndIfDueAsync(VotingId, Now);

            Assert.That(ended, Is.True);
            Assert.That(await context.Notifications.CountAsync(), Is.EqualTo(expectedNotifications));
        }

        [Test]
        public async Task EndIfDueAsync_WhenOptionsTie_SaysItIsATie()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0), (Reader2Id, 1)]);

            await using var context = _database.CreateContext();
            await CreateService(context).EndIfDueAsync(VotingId, Now);

            var notification = await context.Notifications.AsNoTracking().SingleAsync(n => n.ProfileID == ReaderId);
            Assert.That(notification.Title, Is.EqualTo("你在《作品》第 2 集投的「向左走」和其他選項一樣多票"));
            Assert.That(notification.Excerpt, Is.EqualTo("《下一步》「向左走」、「向右走」一樣多票"));
        }

        [Test]
        public async Task EndDueAsync_EndsOnlyDueVotings()
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: []);
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 9, 9, 0, 0), votes: [], votingId: 2);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndDueAsync(Now);

            Assert.That(ended, Is.EqualTo(1));
            var endedIds = await context.Votings.Where(v => v.End).Select(v => v.VotingID).ToListAsync();
            Assert.That(endedIds, Is.EqualTo(new[] { VotingId }));
        }

        [Test]
        public async Task EndDueInNovelAsync_EndsOnlyDueVotingsOfThatNovel()
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Novels.Add(new Novel { NovelID = 2, Title = "別的作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) });
                setup.Episodes.Add(new Episode { EpisodeID = 3, Title = "別的作品第一集", Content = "內容", NovelID = 2, OwnerID = AuthorId, PublishAt = Now.AddDays(-5), UpdateTime = new DateTime(2026, 11, 1) });
                await setup.SaveChangesAsync();
            }

            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: []);
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 9, 9, 0, 0), votes: [], votingId: 2);
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [], votingId: 3, episodeId: 3);

            await using var context = _database.CreateContext();
            var ended = await CreateService(context).EndDueInNovelAsync(1, Now);

            // 還沒到期的（2）和別的作品的（3）都不結束
            Assert.That(ended, Is.EqualTo(1));
            var endedIds = await context.Votings.Where(v => v.End).Select(v => v.VotingID).ToListAsync();
            Assert.That(endedIds, Is.EqualTo(new[] { VotingId }));
        }

        [Test]
        public async Task EndIfDueAsync_WhenNextEpisodeIsScheduledWithoutBasis_RemindsAuthorOnce()
        {
            // UTC 12:00 是台灣時間 20:00；第四集比較晚發布，不是下一集
            await AddScheduledEpisodeAsync(4, Now.Date.AddDays(3));
            await AddScheduledEpisodeAsync(3, Now.Date.AddDays(1).AddHours(12), title: "<第三集>");
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0)]);

            await using (var context = _database.CreateContext())
            {
                await CreateService(context).EndDueAsync(Now);
                await CreateService(context).EndDueAsync(Now.AddMinutes(10));
            }

            await using var query = _database.CreateContext();
            var reminder = await query.Notifications.SingleAsync(n => n.ProfileID == AuthorId);
            Assert.That(reminder.Type, Is.EqualTo(NotificationType.VotingResult));
            Assert.That(reminder.Title, Is.EqualTo("《作品》〈第二集〉的投票「下一步」結束了。〈&lt;第三集&gt;〉排定 12/09 20:00 發布，如果是依這場投票寫成，請到編輯頁標記"));
            Assert.That(reminder.Excerpt, Is.EqualTo("標記後，投票的讀者會在發布時收到通知"));
            Assert.That(reminder.Url, Is.EqualTo("/Episodes/Edit?id=3"));
            Assert.That(reminder.CreatedDate, Is.EqualTo(new DateTime(2026, 12, 8, 10, 0, 0)));
            Assert.That(await query.Notifications.CountAsync(n => n.ProfileID == ReaderId), Is.EqualTo(1));
        }

        /// <summary>
        /// 達到票數上限、在投票當下結束的投票也要提醒，並沿用呼叫端的交易
        /// </summary>
        [Test]
        public async Task EndIfDueAsync_WhenNumberLimitReachedInCallerTransaction_RemindsAuthor()
        {
            await AddScheduledEpisodeAsync(3, Now.AddDays(1));
            await AddVotingAsync(LimitType.Number, numberLimit: 1, votes: [(ReaderId, 0)], votedAt: Now);

            await using (var context = _database.CreateContext())
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                await CreateService(context).EndIfDueAsync(VotingId, Now);
                await transaction.CommitAsync();
            }

            Assert.That(await GetReminderUrlsAsync(), Is.EqualTo(new[] { "/Episodes/Edit?id=3" }));
        }

        [TestCase("published")]
        [TestCase("deleted")]
        [TestCase("marked")]
        [TestCase("voting-already-marked")]
        [TestCase("before-voting")]
        [TestCase("other-novel")]
        [TestCase("no-votes")]
        [TestCase("ended-long-ago")]
        [TestCase("novel-blocked")]
        public async Task EndIfDueAsync_WhenReminderIsNotNeeded_DoesNotRemindAuthor(string state)
        {
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 1, 9, 0, 0), votes: [(ReaderId, 0)], votingId: 99, episodeId: 1);
            await AddVotingAsync(
                LimitType.Time,
                deadLine: new DateTime(2026, 12, state == "ended-long-ago" ? 1 : 8, 9, 0, 0),
                votes: state == "no-votes" ? [] : [(ReaderId, 0)]);
            await using (var setup = _database.CreateContext())
            {
                setup.Novels.Add(new Novel { NovelID = 2, Title = "別的作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) });
                await setup.SaveChangesAsync();
            }

            await AddScheduledEpisodeAsync(
                3,
                state == "published" ? Now : Now.AddDays(1),
                novelId: state == "other-novel" ? 2 : 1,
                isDeleted: state == "deleted",
                basedOnVotingId: state == "marked" ? 99 : null);
            await using (var setup = _database.CreateContext())
            {
                switch (state)
                {
                    case "voting-already-marked":
                        await setup.Episodes.Where(e => e.EpisodeID == 2).ExecuteUpdateAsync(s => s.SetProperty(e => e.BasedOnVotingID, VotingId));
                        break;
                    case "before-voting":
                        await setup.Votings.Where(v => v.VotingID == VotingId).ExecuteUpdateAsync(s => s.SetProperty(v => v.EpisodeID, 3));
                        break;
                    case "novel-blocked":
                        await setup.Novels.Where(n => n.NovelID == 1).ExecuteUpdateAsync(s => s.SetProperty(n => n.Block, true));
                        break;
                }
            }

            await using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).EndIfDueAsync(VotingId, Now), Is.True);
            }

            Assert.That(await GetReminderUrlsAsync(), Is.Empty);
        }

        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public async Task EndDueAsync_WhenTwoVotingsEndBeforeSameEpisode_MergesUnreadReminder(bool isRead, int expected)
        {
            await AddScheduledEpisodeAsync(3, Now.AddDays(1));
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 9, 0, 0), votes: [(ReaderId, 0)]);
            await AddVotingAsync(LimitType.Time, deadLine: new DateTime(2026, 12, 8, 10, 5, 0), votes: [(ReaderId, 0)], votingId: 2);

            await using (var context = _database.CreateContext())
            {
                await CreateService(context).EndDueAsync(Now);
                await context.Notifications.Where(n => n.ProfileID == AuthorId).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, isRead));
                await CreateService(context).EndDueAsync(Now.AddMinutes(10));
            }

            await using var query = _database.CreateContext();
            var reminders = await query.Notifications.Where(n => n.ProfileID == AuthorId).OrderBy(n => n.Id).ToListAsync();
            Assert.That(reminders, Has.Count.EqualTo(expected));
            Assert.That(reminders[^1].CreatedDate, Is.EqualTo(new DateTime(2026, 12, 8, 10, 10, 0)));
            Assert.That(reminders[^1].Title, Does.Contain(isRead ? "依這場投票寫成" : "依其中一場投票寫成"));
        }

        /// <summary>
        /// 作者收到的提醒連到哪些頁面
        /// </summary>
        private async Task<string?[]> GetReminderUrlsAsync()
        {
            await using var context = _database.CreateContext();
            return await context.Notifications.Where(n => n.ProfileID == AuthorId).Select(n => n.Url).ToArrayAsync();
        }

        /// <summary>
        /// 新增一集排定發布的章節
        /// </summary>
        private async Task AddScheduledEpisodeAsync(
            int episodeId, DateTime publishAt, string title = "下一集", int novelId = 1, bool isDeleted = false, int? basedOnVotingId = null)
        {
            await using var context = _database.CreateContext();
            context.Episodes.Add(new Episode
            {
                EpisodeID = episodeId,
                Title = title,
                Content = "內容",
                NovelID = novelId,
                OwnerID = AuthorId,
                PublishAt = publishAt,
                IsScheduled = true,
                IsDeleted = isDeleted,
                BasedOnVotingID = basedOnVotingId,
                UpdateTime = new DateTime(2026, 11, 1),
            });
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 建立以台北時間為伺服器時區的投票結束服務
        /// </summary>
        private VotingEndService CreateService(ApplicationDbContext context) => new(context, Taipei);

        /// <summary>
        /// 在章節（預設第二集）新增一場投票（選項 0「向左走」、選項 1「向右走」）與投票者的票，總票數與 In 幣和票一致
        /// </summary>
        /// <param name="votes">投票者與選的選項（0 或 1）</param>
        private async Task AddVotingAsync(
            LimitType limit,
            (string VoterId, int Option)[] votes,
            DateTime? deadLine = null,
            int? numberLimit = null,
            int? coinLimit = null,
            DateTime? votedAt = null,
            int voteValue = 1,
            int votingId = VotingId,
            int episodeId = 2)
        {
            await using var context = _database.CreateContext();
            var options = new[]
            {
                new NormalOption { NormalOptionID = votingId * 10, Content = "向左走", VotingID = votingId },
                new NormalOption { NormalOptionID = votingId * 10 + 1, Content = "向右走", VotingID = votingId },
            };
            foreach (var (voterId, option) in votes)
            {
                options[option].TotalCoins += voteValue;
            }

            context.Votings.Add(new Voting
            {
                VotingID = votingId,
                Title = "下一步",
                OwnerID = AuthorId,
                EpisodeID = episodeId,
                Policy = PolicyType.Equality,
                Limit = limit,
                DeadLine = deadLine,
                NumberLimit = numberLimit,
                CoinLimit = coinLimit,
                TotalNumber = votes.Length,
                TotalCoins = votes.Length * voteValue,
                NormalOptions = options,
            });
            foreach (var (voterId, option) in votes)
            {
                context.Votes.Add(new Vote { OwnerID = voterId, NormalOptionID = options[option].NormalOptionID, Value = voteValue, CreatedAt = votedAt });
            }

            await context.SaveChangesAsync();
        }
    }
}
