using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;
using DataAccess.Models.StatisticalData;

using Involver.Services;
using Involver.Services.Admin;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #237：分潤清單的待撥、已撥金額與標記撥款；
    /// Issue #397：只撥符合提領條件的特約作家、入帳滿等待天數的月份
    /// </summary>
    [TestFixture]
    public class PayoutServiceTests
    {
        private const string CreatorId = "creator";
        private const string OtherCreatorId = "other";
        private const string AdminId = "admin";

        private static readonly DateOnly September = new(2026, 9, 1);
        private static readonly DateOnly October = new(2026, 10, 1);
        private static readonly DateOnly November = new(2026, 11, 1);

        /// <summary>
        /// 現在時間：十月已滿 30 天（2026/12/01 起可提領），十一月還在等待期（2026/12/31 起）
        /// </summary>
        private static readonly DateTimeOffset Now = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);

        private SqliteTestDatabase _database = null!;
        private IAdminAuditService _auditService = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            var seq = 1;
            foreach (var id in new[] { CreatorId, OtherCreatorId, AdminId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile
                {
                    ProfileID = id,
                    UserName = id,
                    SeqNo = seq++,
                    MonthlyCoins = id == CreatorId ? 7 : 0,
                    Professional = id == CreatorId,
                });
            }

            context.CoinMonthlyBalances.AddRange(
                Balance(CreatorId, September, 100),
                Balance(CreatorId, October, 1000),
                Balance(CreatorId, November, 300),
                Balance(OtherCreatorId, October, 25),
                // 其他幣別不算創作者收入
                new CoinMonthlyBalance { ProfileId = CreatorId, Month = October, CoinType = CoinType.Real, Credits = 999 });

            // 創作者累積有提領門檻數量的付款人，另一位只有 1 位
            context.CoinTransactions.AddRange(Enumerable.Range(0, Parameters.PayoutMinPayers).Select(i => RevenueShare(CreatorId, $"payer{i}")));
            context.CoinTransactions.Add(RevenueShare(OtherCreatorId, "payer0"));

            context.CreatorPayouts.Add(new CreatorPayout { ProfileId = CreatorId, Month = September, Amount = 100, PaidAt = new DateTime(2026, 10, 5) });
            context.SaveChanges();

            _auditService = Substitute.For<IAdminAuditService>();
            _auditService
                .AddAsync(Arg.Any<AdminAuditAction>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new AdminAuditLog { ActorProfileId = AdminId, TargetType = "User" });
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        private static CoinMonthlyBalance Balance(string profileId, DateOnly month, decimal credits) => new()
        {
            ProfileId = profileId,
            Month = month,
            CoinType = CoinType.CreatorIncome,
            Credits = credits,
        };

        /// <summary>
        /// 一筆讀者付款產生的分潤流水帳
        /// </summary>
        /// <param name="creatorId">創作者</param>
        /// <param name="payerId">付款人</param>
        /// <returns>流水帳</returns>
        private static CoinTransaction RevenueShare(string creatorId, string payerId) => new()
        {
            ProfileId = creatorId,
            CoinType = CoinType.CreatorIncome,
            TransactionType = CoinTransactionType.RevenueShare,
            Amount = 1,
            CounterpartyProfileId = payerId,
            CorrelationId = Guid.NewGuid(),
            CreatedAt = new DateTime(2026, 10, 10),
        };

        /// <summary>
        /// 建立撥款服務，提領條件以 <see cref="Now"/> 判斷
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <returns>撥款服務</returns>
        private PayoutService CreateService(ApplicationDbContext context) =>
            new(context, _auditService, new CreatorWithdrawalService(context, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));

        [Test]
        public async Task GetSummariesAsync_WithPaidPendingAndHoldingMonths_SeparatesAmounts()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            var summaries = await service.GetSummariesAsync();
            var creator = summaries.Single(s => s.ProfileId == CreatorId).Withdrawal;
            var other = summaries.Single(s => s.ProfileId == OtherCreatorId).Withdrawal;

            Assert.Multiple(() =>
            {
                Assert.That(creator.UnpaidMonths.Select(m => m.Month), Is.EqualTo(new[] { October, November }));
                Assert.That(creator.WithdrawableMonths.Select(m => m.Month), Is.EqualTo(new[] { October }));
                Assert.That(creator.WithdrawableAmount, Is.EqualTo(1000m));
                Assert.That(creator.HoldingAmount, Is.EqualTo(307m), "十一月與本月累計中的收入還在等待期");
                Assert.That(creator.UnpaidAmount, Is.EqualTo(1307m));
                Assert.That(creator.PaidAmount, Is.EqualTo(100m));
                Assert.That(creator.CanWithdraw, Is.True);
                Assert.That(other.WithdrawableAmount, Is.EqualTo(25m));
                Assert.That(other.CanWithdraw, Is.False);
                Assert.That(summaries.Any(s => s.ProfileId == AdminId), Is.False, "沒有收入的用戶不列出");
                Assert.That(summaries[0].ProfileId, Is.EqualTo(CreatorId), "可以撥款的排前面");
            });
        }

        [Test]
        public async Task MarkPaidAsync_WhenEligible_PaysOnlyWithdrawableMonthsAndWritesAuditLog()
        {
            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);

                var result = await service.MarkPaidAsync(CreatorId, 1000m, "轉帳 123");

                Assert.That(result, Is.EqualTo(new PayoutMarkResult(1, 1000m)));
            }

            using var verify = _database.CreateContext();
            var payout = await verify.CreatorPayouts.SingleAsync(p => p.ProfileId == CreatorId && p.Month == October);

            Assert.Multiple(async () =>
            {
                Assert.That(payout.Amount, Is.EqualTo(1000m));
                Assert.That(payout.PaidByProfileId, Is.EqualTo(AdminId));
                Assert.That(payout.Note, Is.EqualTo("轉帳 123"));
                Assert.That(payout.PaidAt, Is.EqualTo(Now.UtcDateTime));
                Assert.That(await verify.CreatorPayouts.AnyAsync(p => p.Month == November), Is.False, "入帳未滿 30 天的月份不撥");
                await _auditService.Received(1).AddAsync(
                    AdminAuditAction.PayoutMarkedPaid, "User", CreatorId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
            });
        }

        [TestCase(700)]
        [TestCase(1300)]
        public async Task MarkPaidAsync_WhenAmountDiffersFromExpected_DoesNotWritePayout(int expectedAmount)
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            var result = await service.MarkPaidAsync(CreatorId, expectedAmount, null);

            Assert.Multiple(async () =>
            {
                Assert.That(result.Months, Is.EqualTo(0));
                Assert.That(result.Rejection, Does.Contain("1,000").And.Contain($"{expectedAmount:#,0}"));
                Assert.That(await context.CreatorPayouts.CountAsync(p => p.ProfileId == CreatorId), Is.EqualTo(1), "只有原本九月的撥款");
                await _auditService.DidNotReceiveWithAnyArgs().AddAsync(default, default!, default!, default, default, default);
            });
        }

        [Test]
        public async Task MarkPaidAsync_WhenAlreadyPaid_ReturnsZeroMonthsWithRejection()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.MarkPaidAsync(CreatorId, 1000m, null);

            var second = await service.MarkPaidAsync(CreatorId, 1000m, null);

            Assert.Multiple(async () =>
            {
                Assert.That(second.Months, Is.EqualTo(0));
                Assert.That(second.Rejection, Does.Contain("可提領金額還差"));
                Assert.That(await context.CreatorPayouts.CountAsync(p => p.ProfileId == CreatorId), Is.EqualTo(2));
            });
        }

        [Test]
        public async Task MarkPaidAsync_WhenBelowConditions_DoesNotWritePayout()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            var result = await service.MarkPaidAsync(OtherCreatorId, 25m, null);

            Assert.Multiple(async () =>
            {
                Assert.That(result.Months, Is.EqualTo(0));
                Assert.That(result.Rejection, Does.Contain("付款人還差").And.Contain("還不是特約作家"));
                Assert.That(await context.CreatorPayouts.AnyAsync(p => p.ProfileId == OtherCreatorId), Is.False);
                await _auditService.DidNotReceiveWithAnyArgs().AddAsync(default, default!, default!, default, default, default);
            });
        }

        [Test]
        public async Task MarkPaidAsync_WhenNotProfessional_DoesNotWritePayout()
        {
            using var context = _database.CreateContext();
            await context.Profiles
                .Where(p => p.ProfileID == CreatorId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Professional, false));
            var service = CreateService(context);

            var result = await service.MarkPaidAsync(CreatorId, 1000m, null);

            Assert.Multiple(() =>
            {
                Assert.That(result.Months, Is.EqualTo(0));
                Assert.That(result.Rejection, Does.Contain("還不是特約作家").And.Not.Contain("付款人"));
            });
        }

        [Test]
        public async Task MarkPaidAsync_WhenBanned_KeepsIncomeWithoutWritingPayout()
        {
            using var context = _database.CreateContext();
            await context.Profiles
                .Where(p => p.ProfileID == CreatorId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Banned, true));
            var service = CreateService(context);

            var result = await service.MarkPaidAsync(CreatorId, 1000m, null);
            var creator = (await service.GetSummariesAsync()).Single(s => s.ProfileId == CreatorId).Withdrawal;

            Assert.Multiple(async () =>
            {
                Assert.That(result.Months, Is.EqualTo(0));
                Assert.That(result.Rejection, Does.Contain("帳號已被封鎖"));
                Assert.That(await context.CreatorPayouts.CountAsync(p => p.ProfileId == CreatorId), Is.EqualTo(1), "只有原本九月的撥款");
                Assert.That(creator.IsBanned, Is.True);
                Assert.That(creator.CanWithdraw, Is.False);
                Assert.That(creator.WithdrawableAmount, Is.EqualTo(1000m), "收入保留，解除封鎖後可以撥款");
                await _auditService.DidNotReceiveWithAnyArgs().AddAsync(default, default!, default!, default, default, default);
            });
        }
    }
}
