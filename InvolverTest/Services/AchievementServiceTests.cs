using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.StatisticalData;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 成就評估與發放。成就名稱一律用假名稱，不放真正的成就內容
    /// </summary>
    [TestFixture]
    public class AchievementServiceTests
    {
        private const string UserId = "user";
        private const decimal InitialCoins = 10;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = UserId });
            context.Profiles.Add(new Profile { ProfileID = UserId, UserName = UserId, SeqNo = 1, VirtualCoins = InitialCoins });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        private static AchievementService CreateService(ApplicationDbContext context)
        {
            var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
            return new AchievementService(context, new CoinService(context), new AchievementMetricCalculator(context, timeProvider));
        }

        private int _nextId = 1;

        /// <summary>
        /// 新增一個測試成就
        /// </summary>
        private Achievement AddAchievement(
            AchievementMetric metric,
            int threshold = 1,
            AchievementTier tier = AchievementTier.Bronze,
            AchievementCategory category = AchievementCategory.Special,
            decimal? reward = null,
            bool isActive = true)
        {
            var id = _nextId++;
            var achievement = new Achievement
            {
                Code = $"Test{id}",
                Title = $"測試成就{id}",
                Content = $"測試說明{id}",
                Metric = metric,
                Threshold = threshold,
                Tier = tier,
                Category = category,
                Reward = reward,
                IsActive = isActive,
                Icon = "fa-star",
            };

            using var context = _database.CreateContext();
            context.Achievements.Add(achievement);
            context.SaveChanges();
            return achievement;
        }

        /// <summary>
        /// 新增使用者的留言
        /// </summary>
        private void AddComments(int count)
        {
            using var context = _database.CreateContext();
            context.Articles.Add(new Article { Title = "文章", Content = "內容", ProfileID = UserId });
            context.SaveChanges();
            var articleId = context.Articles.Select(a => a.ArticleID).Single();
            for (var i = 0; i < count; i++)
            {
                context.Comments.Add(new Comment { Content = $"留言{i}", ArticleID = articleId, ProfileID = UserId });
            }
            context.SaveChanges();
        }

        /// <summary>
        /// 使用者已解鎖的成就 ID
        /// </summary>
        private async Task<int[]> GetUnlockedIdsAsync()
        {
            using var context = _database.CreateContext();
            return await context.Set<ProfileAchievement>()
                .Where(pa => pa.ProfileID == UserId)
                .Select(pa => pa.AchievementID)
                .OrderBy(id => id)
                .ToArrayAsync();
        }

        /// <summary>
        /// 標記使用者的成就已撤回
        /// </summary>
        private void Revoke(Achievement achievement)
        {
            using var context = _database.CreateContext();
            var revoked = context.Set<ProfileAchievement>()
                .Where(pa => pa.ProfileID == UserId && pa.AchievementID == achievement.AchievementID)
                .ExecuteUpdate(s => s.SetProperty(pa => pa.RevokedAt, new DateTime(2026, 5, 1)));
            Assert.That(revoked, Is.EqualTo(1));
        }

        /// <summary>
        /// 使用者的虛擬 In 幣餘額
        /// </summary>
        private async Task<decimal> GetCoinsAsync()
        {
            using var context = _database.CreateContext();
            return await context.Profiles.Where(p => p.ProfileID == UserId).Select(p => p.VirtualCoins).SingleAsync();
        }

        /// <summary>
        /// 所有 In 幣交易紀錄
        /// </summary>
        private async Task<CoinTransaction[]> GetTransactionsAsync()
        {
            using var context = _database.CreateContext();
            return await context.CoinTransactions.AsNoTracking().OrderBy(t => t.Id).ToArrayAsync();
        }

        [TestCase(AchievementTier.Bronze, 10)]
        [TestCase(AchievementTier.Silver, 30)]
        [TestCase(AchievementTier.Gold, 100)]
        [TestCase(AchievementTier.Platinum, 300)]
        public async Task EvaluateAsync_WhenThresholdReached_UnlocksAndAwardsByTier(AchievementTier tier, int expectedAward)
        {
            var achievement = AddAchievement(AchievementMetric.BetaLogin, tier: tier);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);

            var toast = toasts.Single();
            Assert.That(toast.Header, Is.EqualTo(achievement.Title));
            Assert.That(toast.Body, Is.EqualTo(achievement.Content));
            Assert.That(toast.Award, Is.EqualTo(expectedAward));
            Assert.That(toast.Tier, Is.EqualTo(tier.ToString().ToLowerInvariant()));
            Assert.That(toast.Icon, Is.EqualTo("fa-star"));
            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { achievement.AchievementID }));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + expectedAward));

            var transaction = (await GetTransactionsAsync()).Single();
            Assert.That(transaction.TransactionType, Is.EqualTo(CoinTransactionType.AchievementReward));
            Assert.That(transaction.CoinType, Is.EqualTo(CoinType.Virtual));
            Assert.That(transaction.Amount, Is.EqualTo(expectedAward));
            Assert.That(transaction.ReferenceType, Is.EqualTo(CoinReferenceType.Achievement));
            Assert.That(transaction.ReferenceId, Is.EqualTo(achievement.AchievementID.ToString()));

            using var verify = _database.CreateContext();
            var unlocked = await verify.Set<ProfileAchievement>().SingleAsync();
            Assert.That(unlocked.RewardedCoins, Is.EqualTo(expectedAward));
        }

        [Test]
        public async Task EvaluateAsync_WhenRewardOverridden_AwardsOverride()
        {
            AddAchievement(AchievementMetric.BetaLogin, tier: AchievementTier.Gold, reward: 7);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);

            Assert.That(toasts.Single().Award, Is.EqualTo(7));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + 7));
        }

        [Test]
        public async Task EvaluateAsync_WhenBelowThreshold_DoesNotUnlock()
        {
            AddAchievement(AchievementMetric.CommentsPosted, threshold: 3);
            AddComments(2);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);

            Assert.That(toasts, Is.Empty);
            Assert.That(await GetUnlockedIdsAsync(), Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenSeveralThresholdsReached_UnlocksInThresholdOrder()
        {
            var high = AddAchievement(AchievementMetric.CommentsPosted, threshold: 3);
            var low = AddAchievement(AchievementMetric.CommentsPosted, threshold: 1);
            var tooHigh = AddAchievement(AchievementMetric.CommentsPosted, threshold: 4);
            AddComments(3);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);

            Assert.That(toasts.Select(t => t.Header), Is.EqualTo(new[] { low.Title, high.Title }));
            Assert.That(await GetUnlockedIdsAsync(), Does.Not.Contain(tooHigh.AchievementID));
        }

        [Test]
        public async Task EvaluateAsync_WhenThresholdIsZero_TreatsThresholdAsOne()
        {
            AddAchievement(AchievementMetric.CommentsPosted, threshold: 0);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);

            Assert.That(toasts, Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenAlreadyUnlocked_DoesNotAwardAgain()
        {
            AddAchievement(AchievementMetric.BetaLogin);

            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);
            }

            using (var context = _database.CreateContext())
            {
                var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);
                Assert.That(toasts, Is.Empty);
            }

            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + Parameters.BronzeBadgeAward));
            Assert.That(await GetTransactionsAsync(), Has.Length.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Unlock_WhenRecordDeletedAfterReward_DoesNotAwardAgain(bool isBackfill)
        {
            var achievement = AddAchievement(AchievementMetric.CommentsPosted);
            AddComments(1);

            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
                await context.Set<ProfileAchievement>().ExecuteDeleteAsync();
            }

            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                var toasts = isBackfill
                    ? await service.BackfillAsync(UserId, null, withReward: true)
                    : await service.EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
                Assert.That(toasts.Single().Award, Is.Zero);
            }

            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { achievement.AchievementID }));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + Parameters.BronzeBadgeAward));
            Assert.That(await GetTransactionsAsync(), Has.Length.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Unlock_WhenRevokedAndStillEligible_DoesNotUnlockAgain(bool isBackfill)
        {
            var achievement = AddAchievement(AchievementMetric.CommentsPosted);
            AddComments(1);
            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
            }

            Revoke(achievement);

            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                var toasts = isBackfill
                    ? await service.BackfillAsync(UserId, [achievement.AchievementID], withReward: true)
                    : await service.EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
                Assert.That(toasts, Is.Empty);
            }

            Assert.That(await GetUnlockedIdsAsync(), Is.Empty);
            Assert.That(await GetTransactionsAsync(), Has.Length.EqualTo(1));
        }

        [Test]
        public async Task EvaluateAsync_WhenStarterRevoked_DoesNotCountItForStarterSet()
        {
            var starter = AddAchievement(AchievementMetric.CommentsPosted, category: AchievementCategory.Starter);
            AddComments(1);
            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
            }

            Revoke(starter);
            AddAchievement(AchievementMetric.StarterSet, threshold: 1, category: AchievementCategory.Starter);

            using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.StarterSet]), Is.Empty);
            }
        }

        [Test]
        public async Task EvaluateAsync_WhenOneAchievementRevoked_StillUnlocksOthers()
        {
            var revoked = AddAchievement(AchievementMetric.CommentsPosted, threshold: 1);
            AddComments(2);
            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
            }

            Revoke(revoked);
            var next = AddAchievement(AchievementMetric.CommentsPosted, threshold: 2);

            using (var context = _database.CreateContext())
            {
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
            }

            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { next.AchievementID }));
        }

        [TestCase(true, true, 0)]
        [TestCase(true, false, 0)]
        [TestCase(false, true, 10)]
        [TestCase(false, false, 0)]
        public async Task GrantAsync_WhenRevoked_RestoresRecordAndAwardsAtMostOnce(bool rewardedBefore, bool withReward, int expectedAward)
        {
            var manual = AddAchievement(AchievementMetric.Manual);
            var achieveDate = new DateTime(2026, 2, 3);
            using (var context = _database.CreateContext())
            {
                await CreateService(context).GrantAsync(UserId, manual.AchievementID, rewardedBefore);
                await context.Set<ProfileAchievement>().ExecuteUpdateAsync(s => s.SetProperty(pa => pa.AchieveDate, achieveDate));
            }

            Revoke(manual);

            using (var context = _database.CreateContext())
            {
                var toast = await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward);
                Assert.That(toast!.Award, Is.EqualTo(expectedAward));
                Assert.That(await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward), Is.Null, "恢復後就是已經擁有");
            }

            using var verify = _database.CreateContext();
            var restored = await verify.Set<ProfileAchievement>().AsNoTracking().SingleAsync();
            var totalAward = rewardedBefore || withReward ? Parameters.BronzeBadgeAward : 0;
            Assert.That(restored.RevokedAt, Is.Null);
            Assert.That(restored.AchieveDate, Is.EqualTo(achieveDate));
            Assert.That(restored.RewardedCoins, Is.EqualTo(totalAward));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + totalAward));
        }

        [Test]
        public async Task ProfileAchievements_WhenRevoked_AreExcludedFromNavigations()
        {
            var manual = AddAchievement(AchievementMetric.Manual);
            using (var context = _database.CreateContext())
            {
                await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward: false);
            }

            Revoke(manual);

            // 個人頁的成就數與登入時的載入用 Profile.Achievements，後台列表的擁有人數用 Achievement.ProfileAchievements
            using var verify = _database.CreateContext();
            Assert.That(await verify.Profiles.Where(p => p.ProfileID == UserId).Select(p => p.Achievements!.Count).SingleAsync(), Is.Zero);
            Assert.That((await verify.Profiles.Include(p => p.Achievements).SingleAsync()).Achievements, Is.Empty);
            Assert.That(await verify.Achievements.Select(a => a.ProfileAchievements!.Count).SingleAsync(), Is.Zero);
            Assert.That(await verify.Profiles.AnyAsync(p => p.ProfileAchievements!.Any()), Is.False);
        }

        [Test]
        public async Task EvaluateAsync_WhenAchievementInactive_DoesNotUnlock()
        {
            AddAchievement(AchievementMetric.BetaLogin, isActive: false);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);

            Assert.That(toasts, Is.Empty);
            Assert.That(await GetUnlockedIdsAsync(), Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenManualRequested_DoesNotUnlock()
        {
            AddAchievement(AchievementMetric.Manual);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.Manual]);

            Assert.That(toasts, Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenOtherMetricRequested_DoesNotUnlock()
        {
            AddAchievement(AchievementMetric.BetaLogin);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);

            Assert.That(toasts, Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenLastStarterUnlocked_UnlocksStarterSet()
        {
            AddAchievement(AchievementMetric.BetaLogin, category: AchievementCategory.Starter);
            AddAchievement(AchievementMetric.CommentsPosted, category: AchievementCategory.Starter);
            var starterSet = AddAchievement(AchievementMetric.StarterSet, threshold: 2, category: AchievementCategory.Starter, tier: AchievementTier.Silver);
            AddComments(1);

            using (var context = _database.CreateContext())
            {
                var first = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);
                Assert.That(first, Has.Count.EqualTo(1), "只拿到一個新手成就，還不能解鎖全收集");
            }

            using (var context = _database.CreateContext())
            {
                var second = await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.CommentsPosted]);
                Assert.That(second.Select(t => t.Header).Last(), Is.EqualTo(starterSet.Title));
            }
        }

        [Test]
        public async Task EvaluateAsync_WhenCallerTransactionRolledBack_RollsBackAchievementAndAward()
        {
            AddAchievement(AchievementMetric.BetaLogin);

            using (var context = _database.CreateContext())
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                await CreateService(context).EvaluateAsync(UserId, [AchievementMetric.BetaLogin]);
            }

            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins));
            Assert.That(await GetUnlockedIdsAsync(), Is.Empty);
            Assert.That(await GetTransactionsAsync(), Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenProfileDoesNotExist_ReturnsEmpty()
        {
            AddAchievement(AchievementMetric.BetaLogin);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync("missing", [AchievementMetric.BetaLogin]);

            Assert.That(toasts, Is.Empty);
            Assert.That(await GetTransactionsAsync(), Is.Empty);
        }

        [Test]
        public async Task EvaluateAsync_WhenProfileIdIsNull_ReturnsEmpty()
        {
            AddAchievement(AchievementMetric.BetaLogin);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).EvaluateAsync(null, [AchievementMetric.BetaLogin]);

            Assert.That(toasts, Is.Empty);
        }

        [TestCase(true, 30)]
        [TestCase(false, 0)]
        public async Task GrantAsync_WithManualAchievement_UnlocksWithOrWithoutReward(bool withReward, int expectedAward)
        {
            var manual = AddAchievement(AchievementMetric.Manual, tier: AchievementTier.Silver);

            using var context = _database.CreateContext();
            var toast = await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward);

            Assert.That(toast, Is.Not.Null);
            Assert.That(toast!.Award, Is.EqualTo(expectedAward));
            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { manual.AchievementID }));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + expectedAward));
        }

        [Test]
        public async Task GrantAsync_WithReward_RecordsAdminGrantTransactionType()
        {
            var manual = AddAchievement(AchievementMetric.Manual, tier: AchievementTier.Silver);

            using var context = _database.CreateContext();
            await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward: true);

            // 管理員頒發的獎勵和自己解鎖的分開記錄，異常偵測才不會把它當成大量領獎（Issue #327）
            var transaction = (await GetTransactionsAsync()).Single();
            Assert.That(transaction.TransactionType, Is.EqualTo(CoinTransactionType.AchievementGrantReward));
        }

        [Test]
        public async Task BackfillAsync_WithReward_RecordsAdminGrantTransactionType()
        {
            AddAchievement(AchievementMetric.CommentsPosted, threshold: 2);
            AddComments(3);

            using var context = _database.CreateContext();
            await CreateService(context).BackfillAsync(UserId, null, withReward: true);

            var types = (await GetTransactionsAsync()).Select(t => t.TransactionType).Distinct().ToList();
            Assert.That(types, Is.EqualTo(new[] { CoinTransactionType.AchievementGrantReward }));
        }

        [Test]
        public async Task GrantAsync_WhenAlreadyOwned_ReturnsNullWithoutSecondReward()
        {
            var manual = AddAchievement(AchievementMetric.Manual);

            using (var context = _database.CreateContext())
            {
                await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward: true);
            }

            using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).GrantAsync(UserId, manual.AchievementID, withReward: true), Is.Null);
            }

            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins + 10));
        }

        [Test]
        public async Task GrantAsync_WhenProfileOrAchievementMissing_ReturnsNull()
        {
            var manual = AddAchievement(AchievementMetric.Manual);

            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.GrantAsync("nobody", manual.AchievementID, withReward: true), Is.Null);
            Assert.That(await service.GrantAsync(UserId, 9999, withReward: true), Is.Null);
        }

        [Test]
        public async Task BackfillAsync_WithoutReward_UnlocksEligibleWithoutCoins()
        {
            var comments = AddAchievement(AchievementMetric.CommentsPosted, threshold: 2);
            AddAchievement(AchievementMetric.CommentsPosted, threshold: 5);
            AddComments(3);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).BackfillAsync(UserId, null, withReward: false);

            Assert.That(toasts.Select(t => t.Award), Is.EqualTo(new decimal[] { 0 }));
            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { comments.AchievementID }));
            Assert.That(await GetCoinsAsync(), Is.EqualTo(InitialCoins));
            Assert.That(await GetTransactionsAsync(), Is.Empty);
        }

        [Test]
        public async Task BackfillAsync_WithAchievementIds_OnlyUnlocksThoseAchievements()
        {
            var first = AddAchievement(AchievementMetric.CommentsPosted, threshold: 1);
            AddAchievement(AchievementMetric.CommentsPosted, threshold: 2);
            AddComments(2);

            using var context = _database.CreateContext();
            await CreateService(context).BackfillAsync(UserId, [first.AchievementID], withReward: true);

            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { first.AchievementID }));
        }

        [Test]
        public async Task BackfillAsync_WithLoginMomentAndManualMetrics_DoesNotUnlockThem()
        {
            AddAchievement(AchievementMetric.BetaLogin);
            AddAchievement(AchievementMetric.Manual);

            using var context = _database.CreateContext();
            var toasts = await CreateService(context).BackfillAsync(UserId, null, withReward: true);

            Assert.That(toasts, Is.Empty);
            Assert.That(await GetUnlockedIdsAsync(), Is.Empty);
        }

        [Test]
        public async Task BackfillAsync_WhenStartersUnlocked_UnlocksStarterSetInSameCall()
        {
            var starter = AddAchievement(AchievementMetric.CommentsPosted, category: AchievementCategory.Starter);
            var set = AddAchievement(AchievementMetric.StarterSet, threshold: 1, category: AchievementCategory.Starter);
            AddComments(1);

            using var context = _database.CreateContext();
            await CreateService(context).BackfillAsync(UserId, null, withReward: true);

            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { starter.AchievementID, set.AchievementID }));
        }

        [Test]
        public async Task BackfillAsync_WithStarterAchievementId_AlsoUnlocksStarterSet()
        {
            var starter = AddAchievement(AchievementMetric.CommentsPosted, category: AchievementCategory.Starter);
            var set = AddAchievement(AchievementMetric.StarterSet, threshold: 1, category: AchievementCategory.Starter);
            AddComments(1);

            using var context = _database.CreateContext();
            await CreateService(context).BackfillAsync(UserId, [starter.AchievementID], withReward: true);

            Assert.That(await GetUnlockedIdsAsync(), Is.EqualTo(new[] { starter.AchievementID, set.AchievementID }));
        }
    }
}
