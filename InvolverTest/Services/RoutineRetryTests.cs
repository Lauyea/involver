using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services;
using DataAccess.Services.Recommendations;
using DataAccess.Services.RoutineWork;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 排程的資料庫連線有重試。EF Core 的重試策略不允許在外面自己開交易，而且會把整個交易重做，
    /// 所以排程用到的每個交易都要能在重試策略下執行，並且重做的結果和做一次相同。
    /// 每個測試各跑兩種情況：提交前斷線（交易回復），以及提交後才斷線（資料已經寫入，程式不知道）
    /// </summary>
    [TestFixture(false)]
    [TestFixture(true)]
    public class RoutineRetryTests(bool committed)
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";

        private static readonly DateTime Now = new(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { AuthorId, ReaderId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo, LastTimeLogin = Now });
            }

            context.Novels.AddRange(
                new Novel { NovelID = 1, Title = "作品一", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = Now.AddDays(-9), UpdateTime = Now.AddDays(-1), DailyView = 5 },
                new Novel { NovelID = 2, Title = "作品二", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = Now.AddDays(-9), UpdateTime = Now.AddDays(-1) });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId, UpdateTime = Now.AddHours(-1), PublishAt = Now.AddHours(-1) },
                new Episode { EpisodeID = 2, Title = "第一章", Content = "內容", NovelID = 2, OwnerID = AuthorId, UpdateTime = Now.AddHours(-1), PublishAt = Now.AddHours(-1) });
            context.Articles.Add(new Article { ArticleID = 1, Title = "文章", Content = "內容", ProfileID = AuthorId, Type = ArticleType.General, CreateTime = Now.AddHours(-1), UpdateTime = Now.AddHours(-1) });
            context.Follows.Add(new Follow { FollowerID = ReaderId, ProfileID = AuthorId, UpdateTime = Now.AddDays(-5) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task FollowUpdateNotifier_WhenCommitFailsOnce_NotifiesOnlyOnce()
        {
            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new FollowUpdateNotifier(context, TimeZoneInfo.Utc).RunAsync(Now);
            }

            using var verify = _database.CreateContext();
            Assert.That(await verify.Notifications.CountAsync(), Is.EqualTo(3), "兩個章節與一篇文章各一則");
        }

        [Test]
        public async Task VotingEndService_WhenCommitFailsOnce_EndsAndNotifiesOnlyOnce()
        {
            using (var context = _database.CreateContext())
            {
                context.Votings.Add(new Voting
                {
                    VotingID = 1,
                    Title = "要去哪裡",
                    EpisodeID = 1,
                    OwnerID = AuthorId,
                    Policy = PolicyType.Equality,
                    Limit = LimitType.Time,
                    DeadLine = Now.AddMinutes(-5),
                    CreateTime = Now.AddDays(-2),
                });
                context.NormalOptions.Add(new NormalOption { NormalOptionID = 1, Content = "選項", VotingID = 1 });
                context.Votes.Add(new Vote { NormalOptionID = 1, OwnerID = ReaderId, Value = 0, CreatedAt = Now.AddDays(-1) });
                await context.SaveChangesAsync();
            }

            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new VotingEndService(context, TimeZoneInfo.Utc).EndDueAsync(Now);
            }

            using var verify = _database.CreateContext();
            Assert.That((await verify.Votings.SingleAsync()).End, Is.True);
            Assert.That(await verify.Notifications.CountAsync(n => n.ProfileID == ReaderId), Is.EqualTo(1));
        }

        [Test]
        public async Task RecommendationEngine_WhenCommitFailsOnce_WritesCompleteResult()
        {
            RecommendationRunResult result;
            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                result = await new RecommendationEngine(context).RunAsync(Now);
            }

            using var verify = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(result.Rows + result.RelatedRows, Is.Positive);
                Assert.That(verify.UserRecommendations.Count(), Is.EqualTo(result.Rows));
                Assert.That(verify.RelatedContents.Count(), Is.EqualTo(result.RelatedRows));
            });
        }

        [Test]
        public async Task DailySnapshotService_WhenCommitFailsOnce_WritesOneSnapshot()
        {
            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new DailySnapshotService(context, TimeZoneInfo.Utc).WriteSnapshotAsync(DateOnly.FromDateTime(Now).AddDays(-1));
            }

            using var verify = _database.CreateContext();
            Assert.That((await verify.DailySiteStats.SingleAsync()).Views, Is.EqualTo(5));
            Assert.That(await verify.Novels.SumAsync(n => n.DailyView), Is.Zero);
        }

        [Test]
        public async Task MonthlyCloseService_WhenCommitFailsOnce_SettlesOnlyOnce()
        {
            using (var context = _database.CreateContext())
            {
                (await context.Profiles.SingleAsync(p => p.ProfileID == AuthorId)).MonthlyCoins = 100;
                context.CoinTransactions.Add(new CoinTransaction
                {
                    ProfileId = AuthorId,
                    CoinType = CoinType.CreatorIncome,
                    TransactionType = CoinTransactionType.RevenueShare,
                    Amount = 100,
                    BalanceAfter = 100,
                    CorrelationId = Guid.NewGuid(),
                    CreatedAt = Now.AddMonths(-1),
                });
                await context.SaveChangesAsync();
            }

            var month = MonthlyCloseService.ToTaiwanMonth(Now);
            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new MonthlyCloseService(context).SettleCreatorIncomeAsync(month);
            }

            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new MonthlyCloseService(context).SummarizePendingMonthsAsync(month);
            }

            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new MonthlyCloseService(context).ResetNovelCoinsAsync(month);
            }

            using var verify = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(verify.CoinTransactions.Count(t => t.TransactionType == CoinTransactionType.MonthlySettlement), Is.EqualTo(1));
                Assert.That(verify.Profiles.Single(p => p.ProfileID == AuthorId).MonthlyCoins, Is.Zero);
                Assert.That(verify.CoinMonthlyBalances.Single().Credits, Is.EqualTo(100m));
                Assert.That(verify.RoutineWorkRuns.Count(), Is.EqualTo(1));
            });
        }

        [Test]
        public async Task MissionResetService_WhenCommitFailsOnce_ResetsFlag()
        {
            using (var context = _database.CreateContext())
            {
                context.Missions.Add(new Missions { ProfileID = ReaderId, DailyLogin = true });
                await context.SaveChangesAsync();
            }

            using (var context = _database.CreateContextWithTransientCommitFailure(committed))
            {
                await new MissionResetService(context).ResetDailyAsync(Now);
            }

            using var verify = _database.CreateContext();
            Assert.That((await verify.Missions.SingleAsync()).DailyLogin, Is.False);
        }
    }
}
