using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.RoutineWork;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 每月結算：重跑、晚跑與補跑的結果要和準時跑一次相同
    /// </summary>
    [TestFixture]
    public class MonthlyCloseServiceTests
    {
        private const string CreatorId = "creator";
        private const string ReaderId = "reader";

        private static readonly DateOnly November = new(2026, 11, 1);
        private static readonly DateOnly December = new(2026, 12, 1);
        private static readonly DateOnly January = new(2027, 1, 1);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { CreatorId, ReaderId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
            }

            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        /// <summary>
        /// 台灣時間某月某日 12:00 的 UTC 時間
        /// </summary>
        private static DateTime TaiwanNoon(DateOnly month, int day) => MonthlyCloseService.ToMonthStartUtc(month).AddDays(day - 1).AddHours(12);

        /// <summary>
        /// 加入一筆創作者收入，和網站一樣同時改餘額與寫流水帳
        /// </summary>
        private async Task AddIncomeAsync(decimal amount, DateTime createdAt, CoinTransactionType type = CoinTransactionType.RevenueShare)
        {
            using var context = _database.CreateContext();
            var profile = await context.Profiles.SingleAsync(p => p.ProfileID == CreatorId);
            profile.MonthlyCoins += amount;
            context.CoinTransactions.Add(NewTransaction(CreatorId, CoinType.CreatorIncome, type, amount, profile.MonthlyCoins, createdAt));
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 建立一筆流水帳
        /// </summary>
        private static CoinTransaction NewTransaction(
            string profileId, CoinType coinType, CoinTransactionType type, decimal amount, decimal balanceAfter, DateTime createdAt) => new()
            {
                ProfileId = profileId,
                CoinType = coinType,
                TransactionType = type,
                Amount = amount,
                BalanceAfter = balanceAfter,
                CorrelationId = Guid.NewGuid(),
                CreatedAt = createdAt,
            };

        /// <summary>
        /// 用新的 DbContext 執行，模擬每次排程都是新的執行
        /// </summary>
        private async Task<T> RunAsync<T>(Func<MonthlyCloseService, Task<T>> action)
        {
            using var context = _database.CreateContext();
            return await action(new MonthlyCloseService(context));
        }

        /// <summary>
        /// 創作者目前的本月累計
        /// </summary>
        private async Task<decimal> GetMonthlyCoinsAsync()
        {
            using var context = _database.CreateContext();
            return await context.Profiles.Where(p => p.ProfileID == CreatorId).Select(p => p.MonthlyCoins).SingleAsync();
        }

        [Test]
        public async Task SummarizeMonthAsync_WithTransactions_CalculatesBalancesByTaiwanMonth()
        {
            using (var context = _database.CreateContext())
            {
                var start = MonthlyCloseService.ToMonthStartUtc(December);
                var end = MonthlyCloseService.ToMonthStartUtc(January);
                context.CoinTransactions.AddRange(
                    NewTransaction(ReaderId, CoinType.Virtual, CoinTransactionType.LoginReward, 5, 15, start.AddSeconds(-1)),
                    NewTransaction(ReaderId, CoinType.Virtual, CoinTransactionType.LoginReward, 5, 20, start),
                    NewTransaction(ReaderId, CoinType.Virtual, CoinTransactionType.Vote, -12, 8, end.AddSeconds(-1)),
                    NewTransaction(ReaderId, CoinType.Virtual, CoinTransactionType.LoginReward, 5, 13, end));
                await context.SaveChangesAsync();
            }

            await RunAsync(s => s.SummarizeMonthAsync(December));

            using var verify = _database.CreateContext();
            var balance = await verify.CoinMonthlyBalances.SingleAsync();
            Assert.Multiple(() =>
            {
                Assert.That(balance.Month, Is.EqualTo(December));
                Assert.That(balance.OpeningBalance, Is.EqualTo(15m));
                Assert.That(balance.Credits, Is.EqualTo(5m));
                Assert.That(balance.Debits, Is.EqualTo(12m));
                Assert.That(balance.ClosingBalance, Is.EqualTo(8m));
                Assert.That(balance.TransactionCount, Is.EqualTo(2));
            });
        }

        [Test]
        public async Task SummarizeMonthAsync_WhenRunTwice_WritesNothingTheSecondTime()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await RunAsync(s => s.SummarizeMonthAsync(December));
            var firstId = await GetBalanceIdAsync();

            var rows = await RunAsync(s => s.SummarizeMonthAsync(December));

            Assert.That(rows, Is.Zero);
            Assert.That(await GetBalanceIdAsync(), Is.EqualTo(firstId));
        }

        [Test]
        public async Task SummarizeMonthAsync_WhenLateTransactionWasMissed_RebuildsMonth()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await RunAsync(s => s.SummarizeMonthAsync(December));
            await AddIncomeAsync(20, MonthlyCloseService.ToMonthStartUtc(January).AddMilliseconds(-5));

            await RunAsync(s => s.SummarizeMonthAsync(December));

            using var context = _database.CreateContext();
            Assert.That((await context.CoinMonthlyBalances.SingleAsync()).Credits, Is.EqualTo(120m));
        }

        [Test]
        public async Task SummarizeMonthAsync_WhenOldTransactionsWereArchived_KeepsBalance()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await RunAsync(s => s.SummarizeMonthAsync(December));
            using (var context = _database.CreateContext())
            {
                await context.CoinTransactions.ExecuteDeleteAsync();
            }

            await RunAsync(s => s.SummarizeMonthAsync(December));

            using var verify = _database.CreateContext();
            Assert.That((await verify.CoinMonthlyBalances.SingleAsync()).Credits, Is.EqualTo(100m));
        }

        [Test]
        public async Task SummarizePendingMonthsAsync_WhenEarlierMonthWasMissed_FillsEveryEndedMonth()
        {
            await AddIncomeAsync(30, TaiwanNoon(new DateOnly(2026, 9, 1), 3));
            await RunAsync(s => s.SummarizeMonthAsync(new DateOnly(2026, 9, 1)));
            await AddIncomeAsync(100, TaiwanNoon(November, 10));
            await AddIncomeAsync(50, TaiwanNoon(December, 10));
            await AddIncomeAsync(7, TaiwanNoon(January, 1));

            await RunAsync(s => s.SummarizePendingMonthsAsync(January));

            using var context = _database.CreateContext();
            var credits = (await context.CoinMonthlyBalances.ToListAsync()).ToDictionary(b => b.Month, b => b.Credits);
            Assert.That(credits, Is.EquivalentTo(new System.Collections.Generic.Dictionary<DateOnly, decimal>
            {
                [new DateOnly(2026, 9, 1)] = 30m,
                [November] = 100m,
                [December] = 50m,
            }), "十月沒有交易、一月還沒結束，都不寫");
        }

        [Test]
        public async Task SettleCreatorIncomeAsync_OnTime_ResetsToZeroAndWritesSettlement()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));

            var settled = await RunAsync(s => s.SettleCreatorIncomeAsync(January));

            using var context = _database.CreateContext();
            var settlement = await context.CoinTransactions.SingleAsync(t => t.TransactionType == CoinTransactionType.MonthlySettlement);
            Assert.Multiple(() =>
            {
                Assert.That(settled, Is.EqualTo(1));
                Assert.That(settlement.Amount, Is.EqualTo(-100m));
                Assert.That(settlement.BalanceAfter, Is.Zero);
                Assert.That(settlement.IdempotencyKey, Is.EqualTo("MonthlySettlement:2027-01:creator"));
            });
            Assert.That(await GetMonthlyCoinsAsync(), Is.Zero);
        }

        [Test]
        public async Task SettleCreatorIncomeAsync_WhenRunAgainMidMonth_KeepsThisMonthsIncome()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await RunAsync(s => s.SettleCreatorIncomeAsync(January));
            await AddIncomeAsync(40, TaiwanNoon(January, 5));

            var settled = await RunAsync(s => s.SettleCreatorIncomeAsync(January));

            Assert.That(settled, Is.Zero);
            Assert.That(await GetMonthlyCoinsAsync(), Is.EqualTo(40m));
        }

        [Test]
        public async Task SettleCreatorIncomeAsync_WhenLate_SettlesOnlyIncomeBeforeThisMonth()
        {
            await AddIncomeAsync(60, TaiwanNoon(November, 10));
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await AddIncomeAsync(40, TaiwanNoon(January, 1));

            await RunAsync(s => s.SettleCreatorIncomeAsync(January));

            using var context = _database.CreateContext();
            var settlement = await context.CoinTransactions.SingleAsync(t => t.TransactionType == CoinTransactionType.MonthlySettlement);
            Assert.That(settlement.Amount, Is.EqualTo(-160m));
            Assert.That(settlement.BalanceAfter, Is.EqualTo(40m));
            Assert.That(await GetMonthlyCoinsAsync(), Is.EqualTo(40m));
        }

        [Test]
        public async Task SettleCreatorIncomeAsync_WhenIncomeTakenBackBeforeLateSettlement_NeverSettlesNewIncomeLater()
        {
            await AddIncomeAsync(100, TaiwanNoon(December, 10));
            await AddIncomeAsync(-30, TaiwanNoon(January, 1), CoinTransactionType.AdminAdjust);
            await RunAsync(s => s.SettleCreatorIncomeAsync(January));
            await AddIncomeAsync(50, TaiwanNoon(January, 3));

            await RunAsync(s => s.SettleCreatorIncomeAsync(January));

            using var context = _database.CreateContext();
            var settlement = await context.CoinTransactions.SingleAsync(t => t.TransactionType == CoinTransactionType.MonthlySettlement);
            Assert.That(settlement.Amount, Is.EqualTo(-70m), "剩下多少就扣多少，不會扣成負數");
            Assert.That(await GetMonthlyCoinsAsync(), Is.EqualTo(50m));
        }

        [Test]
        public async Task ResetMonthlyValues_WhenRunAgainMidMonth_KeepsThisMonthsValues()
        {
            using (var context = _database.CreateContext())
            {
                context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹介紹", ProfileID = CreatorId, CreateTime = new DateTime(2026, 1, 1), MonthlyCoins = 9, TotalCoins = 20 });
                context.Articles.Add(new Article { ArticleID = 1, Title = "文章", Content = "內容", ProfileID = CreatorId, Type = ArticleType.General, CreateTime = new DateTime(2026, 1, 1), MonthlyCoins = 9 });
                context.Involvings.Add(new Involving { InvolverID = ReaderId, NovelID = 1, MonthlyValue = 9, TotalValue = 20, LastTime = new DateTime(2026, 12, 1) });
                await context.SaveChangesAsync();
            }

            await ResetAllAsync(January);
            Assert.That(await GetMonthlyValuesAsync(), Is.EqualTo((0m, 0m, 0m)));

            using (var context = _database.CreateContext())
            {
                await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.MonthlyCoins, 3m));
                await context.Articles.ExecuteUpdateAsync(s => s.SetProperty(a => a.MonthlyCoins, 4m));
                await context.Involvings.ExecuteUpdateAsync(s => s.SetProperty(i => i.MonthlyValue, 5m));
            }

            await ResetAllAsync(January);
            Assert.That(await GetMonthlyValuesAsync(), Is.EqualTo((3m, 4m, 5m)), "同一個月重跑不歸零");

            await ResetAllAsync(new DateOnly(2027, 2, 1));
            Assert.That(await GetMonthlyValuesAsync(), Is.EqualTo((0m, 0m, 0m)), "下個月照常歸零");
        }

        /// <summary>
        /// 把三種月累計歸零
        /// </summary>
        private async Task ResetAllAsync(DateOnly month)
        {
            await RunAsync(s => s.ResetNovelCoinsAsync(month));
            await RunAsync(s => s.ResetArticleCoinsAsync(month));
            await RunAsync(s => s.ResetInvolvingValuesAsync(month));
        }

        /// <summary>
        /// 讀取三種月累計
        /// </summary>
        private async Task<(decimal Novel, decimal Article, decimal Involving)> GetMonthlyValuesAsync()
        {
            using var context = _database.CreateContext();
            return (
                await context.Novels.Select(n => n.MonthlyCoins).SingleAsync(),
                await context.Articles.Select(a => a.MonthlyCoins).SingleAsync(),
                await context.Involvings.Select(i => i.MonthlyValue).SingleAsync());
        }

        /// <summary>
        /// 月結的流水號，用來確認沒有刪掉重寫
        /// </summary>
        private async Task<long> GetBalanceIdAsync()
        {
            using var context = _database.CreateContext();
            return await context.CoinMonthlyBalances.Select(b => b.Id).SingleAsync();
        }
    }
}
