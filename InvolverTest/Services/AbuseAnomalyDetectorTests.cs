using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.Abuse;
using DataAccess.Services.Recommendations;

using Involver.Pages.Creator;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #327：帳號異常名單與作者看到的票來源
    /// </summary>
    [TestFixture]
    public class AbuseAnomalyDetectorTests
    {
        private static readonly DateTime Base = new(2026, 12, 1, 10, 0, 0);

        /// <summary>
        /// 在基準時間之後指定分鐘註冊的帳號
        /// </summary>
        private static SuspectAccount Account(string id, int minutes, bool banned = false) =>
            new(id, id, Base.AddMinutes(minutes), banned);

        [Test]
        public void FindClusters_WhenAccountsRegisterTogether_MergesOverlappingWindows()
        {
            // 0、10、20、50 分鐘註冊的四個帳號在 60 分鐘內；200 分鐘後的帳號不在同一群
            var accounts = new[] { Account("a", 0), Account("b", 10), Account("c", 20), Account("d", 50), Account("e", 200) };

            var clusters = AbuseAnomalyDetector.FindClusters(accounts, minutes: 60, minAccounts: 3);

            Assert.That(clusters, Has.Count.EqualTo(1));
            Assert.That(clusters[0].Accounts.Select(a => a.ProfileId), Is.EqualTo(new[] { "a", "b", "c", "d" }));
            Assert.That(clusters[0].From, Is.EqualTo(Base));
            Assert.That(clusters[0].To, Is.EqualTo(Base.AddMinutes(50)));
        }

        [Test]
        public void FindClusters_WhenSpreadOut_ReturnsEmpty()
        {
            var accounts = new[] { Account("a", 0), Account("b", 90), Account("c", 180) };

            Assert.That(AbuseAnomalyDetector.FindClusters(accounts, minutes: 60, minAccounts: 2), Is.Empty);
        }

        [Test]
        public void FindClusters_WithTwoSeparateGroups_ReturnsBoth()
        {
            var accounts = new[] { Account("a", 0), Account("b", 5), Account("c", 300), Account("d", 310) };

            var clusters = AbuseAnomalyDetector.FindClusters(accounts, minutes: 30, minAccounts: 2);

            Assert.That(clusters.Select(c => c.Accounts.Count), Is.EqualTo(new[] { 2, 2 }));
        }

        [Test]
        public void FindConcentratedOptions_CountsOnlyNewAccountsUsingVirtualCoins()
        {
            var votes = new List<VoteSample>
            {
                new(1, "n1", 10, IsVirtual: true, IsNewAccount: true),
                new(1, "n2", 10, IsVirtual: true, IsNewAccount: true),
                new(1, "n3", 10, IsVirtual: true, IsNewAccount: true),
                new(1, "old", 10, IsVirtual: true, IsNewAccount: false),
                new(1, "paid", 10, IsVirtual: false, IsNewAccount: true),
                // 選項 2：新帳號夠多，但只占一小部分
                new(2, "n1", 10, IsVirtual: true, IsNewAccount: true),
                new(2, "n2", 10, IsVirtual: true, IsNewAccount: true),
                new(2, "n3", 10, IsVirtual: true, IsNewAccount: true),
            };
            var totals = new Dictionary<int, OptionTotals> { [1] = new(50, 5), [2] = new(300, 30) };

            var result = AbuseAnomalyDetector.FindConcentratedOptions(votes, totals, minAccounts: 3, minShare: 0.5);

            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].OptionId, Is.EqualTo(1));
            Assert.That(result[0].ProfileIds, Is.EqualTo(new[] { "n1", "n2", "n3" }));
            Assert.That(result[0].Coins, Is.EqualTo(30));
            Assert.That(result[0].IsFree, Is.False);
        }

        [Test]
        public void FindConcentratedOptions_WithFreeVotes_UsesShareOfVotes()
        {
            var votes = new List<VoteSample>
            {
                new(1, "n1", 0, IsVirtual: false, IsNewAccount: true),
                new(1, "n2", 0, IsVirtual: false, IsNewAccount: true),
                new(1, "n3", 0, IsVirtual: false, IsNewAccount: true),
                new(1, "old", 0, IsVirtual: false, IsNewAccount: false),
                // 選項 2：新帳號夠多，但只占一小部分的票
                new(2, "n1", 0, IsVirtual: false, IsNewAccount: true),
                new(2, "n2", 0, IsVirtual: false, IsNewAccount: true),
                new(2, "n3", 0, IsVirtual: false, IsNewAccount: true),
                // 選項 3：新帳號不夠多
                new(3, "n1", 0, IsVirtual: false, IsNewAccount: true),
            };
            var totals = new Dictionary<int, OptionTotals> { [1] = new(0, 4), [2] = new(0, 30), [3] = new(0, 1) };

            var result = AbuseAnomalyDetector.FindConcentratedOptions(votes, totals, minAccounts: 3, minShare: 0.5);

            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].OptionId, Is.EqualTo(1));
            Assert.That(result[0].IsFree, Is.True);
            Assert.That(result[0].ProfileIds, Is.EqualTo(new[] { "n1", "n2", "n3" }));
            Assert.That(result[0].Votes, Is.EqualTo(3));
        }

        [Test]
        public async Task DetectAsync_ExcludesAdminGrantedRewardsFromBursts()
        {
            using var database = new SqliteTestDatabase();
            var utcNow = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
            using (var context = database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = "farmer", UserName = "farmer" });
                context.Profiles.Add(new Profile { ProfileID = "farmer", UserName = "farmer", SeqNo = 1, EnrollmentDate = utcNow });
                context.Users.Add(new InvolverUser { Id = "giveaway", UserName = "giveaway" });
                context.Profiles.Add(new Profile { ProfileID = "giveaway", UserName = "giveaway", SeqNo = 2, EnrollmentDate = utcNow.AddYears(-1) });
                for (int i = 0; i < 3; i++)
                {
                    context.CoinTransactions.Add(Reward("farmer", CoinTransactionType.AchievementReward, utcNow.AddHours(-i)));
                    context.CoinTransactions.Add(Reward("giveaway", CoinTransactionType.AchievementGrantReward, utcNow.AddHours(-i)));
                }

                // 觀察時間以前的獎勵不算
                context.CoinTransactions.Add(Reward("giveaway", CoinTransactionType.AchievementReward, utcNow.AddDays(-3)));
                await context.SaveChangesAsync();
            }

            using var check = database.CreateContext();
            var settings = new RecommendationSettings { AbuseRewardWindowHours = 24, AbuseRewardMinCount = 3 };
            var report = await new AbuseAnomalyDetector(check).DetectAsync(settings, utcNow, utcNow);

            Assert.That(report.RewardBursts.Select(b => b.Account.ProfileId), Is.EqualTo(new[] { "farmer" }));
            Assert.That(report.RewardBursts[0].Coins, Is.EqualTo(30));
            Assert.That(report.OpenSuspectCount, Is.EqualTo(1));
        }

        [TestCase(10, CoinType.Virtual, 1.0)]
        [TestCase(0, null, 0.75)]
        public async Task DetectAsync_FindsNewAccountsVotingTogether(int value, CoinType? coinType, double expectedShare)
        {
            using var database = new SqliteTestDatabase();
            var utcNow = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
            using (var context = database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
                context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", SeqNo = 1, EnrollmentDate = utcNow.AddYears(-1) });
                context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹", ProfileID = "author" });
                context.Episodes.Add(new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = "author" });
                context.Votings.Add(new Voting { VotingID = 1, Title = "結局", EpisodeID = 1, OwnerID = "author", Policy = PolicyType.Liberty, Limit = LimitType.Time });
                context.NormalOptions.Add(new NormalOption { NormalOptionID = 1, Content = "選項一", VotingID = 1, TotalCoins = 3 * value });
                // 有效票數：觀察期間以前的票也算，撤銷的不算
                context.Votes.Add(new Vote { OwnerID = "author", NormalOptionID = 1, Value = 0, CreatedAt = utcNow.AddDays(-30) });
                context.Votes.Add(new Vote { OwnerID = "author", NormalOptionID = 1, Value = 0, CreatedAt = utcNow.AddDays(-30), RevokedAt = utcNow });
                for (int i = 0; i < 3; i++)
                {
                    var id = $"new{i}";
                    // 本機時間與 UTC 相同（localNow = utcNow），註冊一小時後投票
                    context.Users.Add(new InvolverUser { Id = id, UserName = id });
                    context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = 10 + i, EnrollmentDate = utcNow.AddHours(-2) });
                    context.Votes.Add(new Vote { OwnerID = id, NormalOptionID = 1, Value = value, CoinType = coinType, CreatedAt = utcNow.AddHours(-1) });
                }

                await context.SaveChangesAsync();
            }

            using var check = database.CreateContext();
            var settings = new RecommendationSettings { TrustMinAccountAgeDays = 7, AbuseVoteMinAccounts = 3, AbuseVoteMinShare = 0.5 };
            var report = await new AbuseAnomalyDetector(check).DetectAsync(settings, utcNow, utcNow);

            Assert.That(report.VoteConcentrations, Has.Count.EqualTo(1));
            var item = report.VoteConcentrations[0];
            Assert.That(item.VotingTitle, Is.EqualTo("結局"));
            Assert.That(item.OptionContent, Is.EqualTo("選項一"));
            Assert.That(item.Accounts, Has.Count.EqualTo(3));
            Assert.That(item.IsFree, Is.EqualTo(value == 0));
            Assert.That(item.Share, Is.EqualTo(expectedShare).Within(1e-9));
        }

        [Test]
        public async Task DetectAsync_FindsWorksViewedMostlyBySingleViewSessions()
        {
            using var database = new SqliteTestDatabase();
            var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
            const int sessions = AbuseAnomalyDetector.ViewMinSessions;
            using (var context = database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
                context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", SeqNo = 1, EnrollmentDate = now.AddYears(-1) });
                context.Novels.AddRange(
                    NewNovel(1, "集中"),
                    NewNovel(2, "同一批人也看別的作品"),
                    NewNovel(3, "已封鎖", block: true),
                    NewNovel(4, "人數不夠"),
                    NewNovel(5, "觀察期間以前"));
                context.Articles.Add(new Article { ArticleID = 1, Title = "文章", Content = "內容", ProfileID = "author" });
                await context.SaveChangesAsync();

                for (int i = 0; i < sessions; i++)
                {
                    context.Views.AddRange(
                        new View { NovelId = 1, SessionId = $"a{i}", CreateTime = now.AddHours(-1) },
                        new View { NovelId = 2, SessionId = $"b{i}", CreateTime = now.AddHours(-1) },
                        new View { NovelId = 4, SessionId = $"b{i}", CreateTime = now.AddHours(-1) },
                        new View { NovelId = 3, SessionId = $"c{i}", CreateTime = now.AddHours(-1) },
                        new View { NovelId = 5, SessionId = $"d{i}", CreateTime = now.AddDays(-8) },
                        new View { ArticleId = 1, SessionId = $"e{i}", CreateTime = now.AddDays(-6) });
                }

                // 會員的觀看算進總數，不算工作階段
                context.Views.Add(new View { NovelId = 1, UserId = "author", SessionId = "member", CreateTime = now.AddHours(-1) });
                await context.SaveChangesAsync();
            }

            using var check = database.CreateContext();
            var report = await new AbuseAnomalyDetector(check).DetectAsync(new RecommendationSettings(), now, now);

            Assert.That(report.ViewConcentrations, Is.EqualTo(new[]
            {
                new ViewConcentration(ContentKey.Novel(1), "集中", sessions, sessions + 1),
                new ViewConcentration(ContentKey.Article(1), "文章", sessions, sessions),
            }));
            Assert.That(report.IsEmpty, Is.False);
            Assert.That(report.OpenSuspectCount, Is.Zero);

            static Novel NewNovel(int id, string title, bool block = false) =>
                new() { NovelID = id, Title = title, Introduction = "介紹", ProfileID = "author", Block = block };
        }

        [Test]
        public void SummarizeSources_ComputesSharesByCoinsAndIgnoresRevokedVotes()
        {
            var votedAt = new DateTime(2026, 12, 7, 0, 0, 0);
            var newAccount = votedAt.AddDays(-1);
            var oldAccount = votedAt.AddYears(-1);
            var votes = new[]
            {
                new VoteSource(1, 30, CoinType.Virtual, votedAt, false, newAccount),
                new VoteSource(1, 10, CoinType.Real, votedAt, false, oldAccount),
                new VoteSource(2, 60, CoinType.Virtual, votedAt, false, oldAccount),
                // 撤銷的票不計入比例
                new VoteSource(1, 100, CoinType.Virtual, votedAt, true, newAccount),
                // 舊票無法判斷
                new VoteSource(2, 0, null, null, false, newAccount),
            };

            var stats = ReadersModel.SummarizeSources(votes, PolicyType.Liberty, winnerOptionId: 2, newAccountDays: 7, TimeSpan.Zero);

            Assert.That(stats.NewAccountShare, Is.EqualTo(0.3).Within(1e-9));
            Assert.That(stats.WinnerNewAccountShare, Is.EqualTo(0).Within(1e-9));
            Assert.That(stats.VirtualShare, Is.EqualTo(0.9).Within(1e-9));
            Assert.That(stats.RevokedVotes, Is.EqualTo(1));
            Assert.That(stats.UnknownVotes, Is.EqualTo(1));
        }

        [Test]
        public void SummarizeSources_WithFreeVotes_UsesVoteCounts()
        {
            var votedAt = new DateTime(2026, 12, 7, 0, 0, 0);
            var votes = new[]
            {
                new VoteSource(1, 0, null, votedAt, false, votedAt.AddDays(-1)),
                new VoteSource(1, 0, null, votedAt, false, votedAt.AddYears(-1)),
                new VoteSource(2, 0, null, votedAt, false, votedAt.AddYears(-1)),
                new VoteSource(2, 0, null, votedAt, false, votedAt.AddYears(-1)),
            };

            var stats = ReadersModel.SummarizeSources(votes, PolicyType.Equality, winnerOptionId: 1, newAccountDays: 7, TimeSpan.Zero);

            Assert.That(stats.NewAccountShare, Is.EqualTo(0.25).Within(1e-9));
            Assert.That(stats.WinnerNewAccountShare, Is.EqualTo(0.5).Within(1e-9));
            Assert.That(stats.VirtualShare, Is.Null);
        }

        /// <summary>
        /// 一筆成就獎勵的流水帳
        /// </summary>
        private static CoinTransaction Reward(string profileId, CoinTransactionType type, DateTime createdAt) => new()
        {
            ProfileId = profileId,
            CoinType = CoinType.Virtual,
            TransactionType = type,
            Amount = 10,
            BalanceAfter = 10,
            ReferenceType = CoinReferenceType.Achievement,
            ReferenceId = "1",
            CorrelationId = Guid.NewGuid(),
            CreatedAt = createdAt,
        };
    }
}
