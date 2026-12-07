using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.Abuse;

using Involver.Services.Admin;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #327：封鎖帳號時撤銷投票、解除封鎖時恢復
    /// </summary>
    [TestFixture]
    public class VoteRevocationServiceTests
    {
        private const string VoterId = "voter";
        private const string OtherId = "other";
        private const string AuthorId = "author";

        /// <summary>
        /// 現在時間：本月中
        /// </summary>
        private static readonly DateTime Now = new(2026, 12, 15, 4, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;
        private INotificationSetter _notificationSetter = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _notificationSetter = Substitute.For<INotificationSetter>();

            using var context = _database.CreateContext();
            foreach (var id in new[] { VoterId, OtherId, AuthorId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
            }

            context.Profiles.Add(new Profile { ProfileID = VoterId, UserName = VoterId, SeqNo = 1 });
            context.Profiles.Add(new Profile { ProfileID = OtherId, UserName = OtherId, SeqNo = 2 });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 3 });
            // 作品：本月 30（本月的票）＋上個月以前的 120
            context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹", ProfileID = AuthorId, MonthlyCoins = 30, TotalCoins = 150 });
            context.Episodes.Add(new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Votings.Add(new Voting
            {
                VotingID = 1,
                Title = "結局",
                Policy = PolicyType.Liberty,
                Limit = LimitType.Number,
                End = true,
                EpisodeID = 1,
                OwnerID = AuthorId,
                TotalCoins = 150,
                TotalNumber = 4,
            });
            context.NormalOptions.Add(new NormalOption { NormalOptionID = 1, Content = "選項一", VotingID = 1, TotalCoins = 50 });
            context.NormalOptions.Add(new NormalOption { NormalOptionID = 2, Content = "選項二", VotingID = 1, TotalCoins = 100 });
            context.Votes.AddRange(
                // 本月的虛擬 In 幣票
                new Vote { VoteID = 1, OwnerID = VoterId, NormalOptionID = 1, Value = 30, CoinType = CoinType.Virtual, CreatedAt = Now.AddDays(-1) },
                // 上個月的舊票（沒有幣別）
                new Vote { VoteID = 2, OwnerID = VoterId, NormalOptionID = 1, Value = 20, CoinType = null, CreatedAt = Now.AddMonths(-1) },
                // 實體 In 幣的票不自動撤銷
                new Vote { VoteID = 3, OwnerID = VoterId, NormalOptionID = 2, Value = 50, CoinType = CoinType.Real, CreatedAt = Now.AddDays(-2) },
                // 別人的票不受影響
                new Vote { VoteID = 4, OwnerID = OtherId, NormalOptionID = 2, Value = 50, CoinType = CoinType.Virtual, CreatedAt = Now.AddDays(-2) });
            // 讀者參與：總累積 30＋20＋50，本月 30＋50
            context.Involvings.Add(new Involving { InvolverID = VoterId, NovelID = 1, Value = 30, MonthlyValue = 80, TotalValue = 100, LastTime = Now });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        /// <summary>
        /// 建立服務（通知用替身）
        /// </summary>
        private VoteRevocationService CreateService(ApplicationDbContext context) => new(context, _notificationSetter);

        [Test]
        public async Task RevokeAsync_WithVirtualVotes_SubtractsTotalsAndMarksVotes()
        {
            await using var context = _database.CreateContext();

            var result = await CreateService(context).RevokeAsync(VoterId, Now);

            Assert.That(result.Votes, Is.EqualTo(2));
            Assert.That(result.Coins, Is.EqualTo(50));
            Assert.That(result.EndedVotings, Is.EqualTo(1));

            await using var check = _database.CreateContext();
            Assert.That((await check.NormalOptions.FindAsync(1))!.TotalCoins, Is.EqualTo(0));
            Assert.That((await check.NormalOptions.FindAsync(2))!.TotalCoins, Is.EqualTo(100));
            var voting = await check.Votings.SingleAsync();
            Assert.That(voting.TotalCoins, Is.EqualTo(100));
            Assert.That(voting.TotalNumber, Is.EqualTo(2));
            Assert.That(voting.End, Is.True);
            var novel = await check.Novels.SingleAsync();
            Assert.That(novel.TotalCoins, Is.EqualTo(100));
            // 只有本月的 30 從月累積扣回，上個月的票已經在月初歸零
            Assert.That(novel.MonthlyCoins, Is.EqualTo(0));
            var involving = await check.Involvings.SingleAsync();
            Assert.That(involving.TotalValue, Is.EqualTo(50));
            Assert.That(involving.MonthlyValue, Is.EqualTo(50));

            var revoked = await check.Votes.Where(v => v.RevokedAt != null).Select(v => v.VoteID).OrderBy(id => id).ToListAsync();
            Assert.That(revoked, Is.EqualTo(new[] { 1, 2 }));
            await _notificationSetter.Received(1).ForVotesRevokedAsync(AuthorId, "結局", 2, false, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RestoreAsync_AfterRevoke_RestoresTotals()
        {
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).RevokeAsync(VoterId, Now);
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateService(context).RestoreAsync(VoterId, Now);
                Assert.That(result.Votes, Is.EqualTo(2));
            }

            await using var check = _database.CreateContext();
            Assert.That((await check.NormalOptions.FindAsync(1))!.TotalCoins, Is.EqualTo(50));
            var voting = await check.Votings.SingleAsync();
            Assert.That(voting.TotalCoins, Is.EqualTo(150));
            Assert.That(voting.TotalNumber, Is.EqualTo(4));
            var novel = await check.Novels.SingleAsync();
            Assert.That(novel.TotalCoins, Is.EqualTo(150));
            Assert.That(novel.MonthlyCoins, Is.EqualTo(30));
            var involving = await check.Involvings.SingleAsync();
            Assert.That(involving.TotalValue, Is.EqualTo(100));
            Assert.That(involving.MonthlyValue, Is.EqualTo(80));
            Assert.That(await check.Votes.AnyAsync(v => v.RevokedAt != null), Is.False);
            await _notificationSetter.Received(1).ForVotesRevokedAsync(AuthorId, "結局", 2, true, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RevokeAsync_WhenCalledTwice_DoesNotSubtractAgain()
        {
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).RevokeAsync(VoterId, Now);
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateService(context).RevokeAsync(VoterId, Now);
                Assert.That(result.Votes, Is.EqualTo(0));
            }

            await using var check = _database.CreateContext();
            Assert.That((await check.Novels.SingleAsync()).TotalCoins, Is.EqualTo(100));
        }

        [Test]
        public async Task GetSummaryAsync_SeparatesRealAndRevokedVotes()
        {
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).RevokeAsync(VoterId, Now);
            }

            await using var check = _database.CreateContext();
            var summary = await CreateService(check).GetSummaryAsync(VoterId);

            Assert.That(summary, Is.EqualTo(new VoteRevocationSummary(0, 0, 1, 2)));
        }

        [Test]
        public void MonthStartUtc_ReturnsTaiwanMonthStartInUtc()
        {
            // 台灣時間 12/1 07:00 還是 12 月；UTC 11/30 15:59 是台灣時間 11/30 23:59
            Assert.That(VoteTrust.MonthStartUtc(new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc)), Is.EqualTo(new DateTime(2026, 11, 30, 16, 0, 0)));
            Assert.That(VoteTrust.MonthStartUtc(new DateTime(2026, 11, 30, 15, 59, 0, DateTimeKind.Utc)), Is.EqualTo(new DateTime(2026, 10, 31, 16, 0, 0)));
        }

        [Test]
        public void WasNewAccountWhenVoting_ComparesAccountAgeAtVoteTime()
        {
            var offset = TimeSpan.FromHours(8);
            var enrolledLocal = new DateTime(2026, 12, 1, 8, 0, 0); // UTC 12/1 00:00

            Assert.That(VoteTrust.WasNewAccountWhenVoting(new DateTime(2026, 12, 7, 23, 0, 0), enrolledLocal, 7, offset), Is.True);
            Assert.That(VoteTrust.WasNewAccountWhenVoting(new DateTime(2026, 12, 8, 0, 0, 0), enrolledLocal, 7, offset), Is.False);
            Assert.That(VoteTrust.WasNewAccountWhenVoting(null, enrolledLocal, 7, offset), Is.False);
            Assert.That(VoteTrust.WasNewAccountWhenVoting(new DateTime(2026, 12, 2), enrolledLocal, 0, offset), Is.False);
        }
    }
}
