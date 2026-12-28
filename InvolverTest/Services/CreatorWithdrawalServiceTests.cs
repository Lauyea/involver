using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.StatisticalData;

using Involver.Services;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #397：創作者收入累積與提領條件（付款人數、可提領金額、入帳等待天數、特約作家）
    /// </summary>
    [TestFixture]
    public class CreatorWithdrawalServiceTests
    {
        private const string CreatorId = "creator";
        private const string NewcomerId = "newcomer";

        private static readonly DateOnly October = new(2026, 10, 1);

        /// <summary>
        /// 十月可以提領的時間：十月最後一天（台灣時間）結束後滿 30 天，2026/11/30 16:00 UTC（台灣 12/01 00:00）
        /// </summary>
        private static readonly DateTime OctoberWithdrawableAtUtc = new(2026, 11, 30, 16, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            var seq = 1;
            foreach (var id in new[] { CreatorId, NewcomerId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seq++, Professional = id == NewcomerId });
            }

            context.CoinMonthlyBalances.Add(new CoinMonthlyBalance
            {
                ProfileId = CreatorId,
                Month = October,
                CoinType = CoinType.CreatorIncome,
                Credits = 1200,
            });

            context.CoinTransactions.AddRange(
                Transaction(CoinTransactionType.RevenueShare, 6, "reader-a"),
                Transaction(CoinTransactionType.RevenueShare, 8, "reader-a"),
                Transaction(CoinTransactionType.RevenueShare, 3, "reader-b"),
                // 自己贊助自己、沒有付款人、不是分潤、月結歸零，都不算付款人
                Transaction(CoinTransactionType.RevenueShare, 5, CreatorId),
                Transaction(CoinTransactionType.RevenueShare, 5, null),
                Transaction(CoinTransactionType.AdminAdjust, 5, "reader-c"),
                Transaction(CoinTransactionType.MonthlySettlement, -14, "reader-d"));

            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        /// <summary>
        /// 創作者收入的流水帳
        /// </summary>
        /// <param name="type">交易類型</param>
        /// <param name="amount">金額</param>
        /// <param name="counterpartyId">付款人；null 表示沒有交易對象</param>
        /// <returns>流水帳</returns>
        private static CoinTransaction Transaction(CoinTransactionType type, decimal amount, string? counterpartyId) => new()
        {
            ProfileId = CreatorId,
            CoinType = CoinType.CreatorIncome,
            TransactionType = type,
            Amount = amount,
            CounterpartyProfileId = counterpartyId,
            CorrelationId = Guid.NewGuid(),
            CreatedAt = new DateTime(2026, 10, 10),
        };

        /// <summary>
        /// 建立指定現在時間的服務
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcNow">現在時間（UTC）</param>
        /// <returns>服務</returns>
        private static CreatorWithdrawalService CreateService(ApplicationDbContext context, DateTime utcNow) =>
            new(context, new FixedTimeProvider(new DateTimeOffset(utcNow)));

        [Test]
        public async Task GetStatusAsync_WithRevenueShareTransactions_CountsDistinctPayersExcludingSelf()
        {
            using var context = _database.CreateContext();

            var status = await CreateService(context, OctoberWithdrawableAtUtc).GetStatusAsync(CreatorId);

            Assert.Multiple(() =>
            {
                Assert.That(status.PayerCount, Is.EqualTo(2));
                Assert.That(status.PayersShort, Is.EqualTo(Parameters.PayoutMinPayers - 2));
            });
        }

        [Test]
        public async Task GetStatusAsync_BeforeHoldDaysPass_KeepsMonthInHolding()
        {
            using var context = _database.CreateContext();

            var status = await CreateService(context, OctoberWithdrawableAtUtc.AddTicks(-1)).GetStatusAsync(CreatorId);

            Assert.Multiple(() =>
            {
                Assert.That(status.WithdrawableAmount, Is.EqualTo(0m));
                Assert.That(status.HoldingAmount, Is.EqualTo(1200m));
                Assert.That(status.UnpaidAmount, Is.EqualTo(1200m));
                Assert.That(status.NextWithdrawableOn, Is.EqualTo(new DateOnly(2026, 12, 1)));
            });
        }

        [Test]
        public async Task GetStatusAsync_WhenHoldDaysPass_CountsMonthAsWithdrawable()
        {
            using var context = _database.CreateContext();

            var status = await CreateService(context, OctoberWithdrawableAtUtc).GetStatusAsync(CreatorId);

            Assert.Multiple(() =>
            {
                Assert.That(status.WithdrawableAmount, Is.EqualTo(1200m));
                Assert.That(status.AmountShort, Is.EqualTo(0m));
                Assert.That(status.NextWithdrawableOn, Is.Null);
                Assert.That(status.MissingConditions, Is.EqualTo(new[] { $"付款人還差 {Parameters.PayoutMinPayers - 2:N0} 位", "還不是特約作家" }));
            });
        }

        [Test]
        public async Task GetStatusAsync_WhenNoIncome_ReturnsZeroAmountsWithProfessionalFlag()
        {
            using var context = _database.CreateContext();

            var status = await CreateService(context, OctoberWithdrawableAtUtc).GetStatusAsync(NewcomerId);

            Assert.Multiple(() =>
            {
                Assert.That(status.ProfileId, Is.EqualTo(NewcomerId));
                Assert.That(status.IsProfessional, Is.True);
                Assert.That(status.UnpaidAmount, Is.EqualTo(0m));
                Assert.That(status.PayerCount, Is.EqualTo(0));
                Assert.That(status.CanWithdraw, Is.False);
            });
        }

        [Test]
        public async Task GetStatusesAsync_WithIncomeAndNoIncomeCreators_ListsOnlyCreatorsWithIncome()
        {
            using var context = _database.CreateContext();

            var statuses = await CreateService(context, OctoberWithdrawableAtUtc).GetStatusesAsync();

            Assert.That(statuses.Select(s => s.ProfileId), Is.EqualTo(new[] { CreatorId }));
        }

        [Test]
        public void GetWithdrawableAtUtc_ForOctober_ReturnsHoldDaysAfterTaiwanMonthEnd()
        {
            var withdrawableAt = CreatorWithdrawalService.GetWithdrawableAtUtc(October);

            Assert.That(withdrawableAt, Is.EqualTo(OctoberWithdrawableAtUtc));
        }

        [Test]
        public void CanWithdraw_WhenConditionsMetButNotProfessional_ReturnsFalse()
        {
            var month = new UnpaidIncomeMonth(October, Parameters.PayoutMinAmount, OctoberWithdrawableAtUtc, true);
            var status = new CreatorWithdrawalStatus
            {
                ProfileId = CreatorId,
                PayerCount = Parameters.PayoutMinPayers,
                UnpaidMonths = [month],
            };
            var professional = new CreatorWithdrawalStatus
            {
                ProfileId = CreatorId,
                PayerCount = Parameters.PayoutMinPayers,
                UnpaidMonths = [month],
                IsProfessional = true,
            };

            Assert.Multiple(() =>
            {
                Assert.That(status.MeetsConditions, Is.True, "符合條件就可以申請特約作家");
                Assert.That(status.CanWithdraw, Is.False);
                Assert.That(professional.CanWithdraw, Is.True);
                Assert.That(professional.MissingConditions, Is.Empty);
            });
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void CanApplyProfessional_WhenConditionsMet_RequiresUnbannedNonProfessional(bool professional, bool banned, bool expected)
        {
            var status = new CreatorWithdrawalStatus
            {
                ProfileId = CreatorId,
                IsProfessional = professional,
                IsBanned = banned,
                PayerCount = Parameters.PayoutMinPayers,
                UnpaidMonths = [new UnpaidIncomeMonth(October, Parameters.PayoutMinAmount, OctoberWithdrawableAtUtc, true)],
            };

            Assert.That(status.CanApplyProfessional, Is.EqualTo(expected));
        }
    }
}
