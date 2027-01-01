using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;

using Involver.Models.ViewModels;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 前台的成就查詢。成就名稱一律用假名稱
    /// </summary>
    [TestFixture]
    public class AchievementProfileServiceTests
    {
        private const string UserId = "user";
        private const string OtherId = "other";

        private SqliteTestDatabase _database = null!;
        private int _nextSeqNo = 1;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            var seqNo = 1;
            foreach (var id in new[] { UserId, OtherId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        /// <summary>
        /// 新增一個測試成就
        /// </summary>
        private Achievement AddAchievement(string code, AchievementCategory category = AchievementCategory.Special, AchievementTier tier = AchievementTier.Bronze, bool isHidden = false)
        {
            var achievement = new Achievement
            {
                Code = code,
                Title = $"名稱{code}",
                Content = $"說明{code}",
                Category = category,
                Tier = tier,
                IsHidden = isHidden,
                Icon = "fa-star",
            };

            using var context = _database.CreateContext();
            context.Achievements.Add(achievement);
            context.SaveChanges();
            return achievement;
        }

        /// <summary>
        /// 讓使用者取得成就
        /// </summary>
        private void Unlock(string profileId, Achievement achievement, DateTime unlockedAt, decimal rewardedCoins = 10, DateTime? revokedAt = null)
        {
            using var context = _database.CreateContext();
            context.Set<ProfileAchievement>().Add(new ProfileAchievement
            {
                ProfileID = profileId,
                AchievementID = achievement.AchievementID,
                AchieveDate = unlockedAt,
                RewardedCoins = rewardedCoins,
                RevokedAt = revokedAt,
                SeqNo = _nextSeqNo++,
            });
            context.SaveChanges();
        }

        /// <summary>
        /// 新增一則大放送通知
        /// </summary>
        private void AddGiveawayNotification(string profileId, bool isRead = false)
        {
            using var context = _database.CreateContext();
            context.Notifications.Add(new Notification
            {
                ProfileID = profileId,
                Type = NotificationType.AchievementGiveaway,
                Title = "大放送",
                IsRead = isRead,
                CreatedDate = new DateTime(2026, 12, 1),
            });
            context.SaveChanges();
        }

        /// <summary>
        /// 建立待測的服務
        /// </summary>
        private static AchievementProfileService CreateService(ApplicationDbContext context) => new(context);

        [Test]
        public async Task GetUnlockedAsync_WhenRevoked_ExcludesFromListTotalsAndRarity()
        {
            var shared = AddAchievement("Shared", AchievementCategory.Reader);
            var revoked = AddAchievement("Revoked", AchievementCategory.Creator);
            Unlock(UserId, shared, new DateTime(2026, 1, 1));
            Unlock(OtherId, shared, new DateTime(2026, 1, 1), revokedAt: new DateTime(2026, 2, 1));
            Unlock(UserId, revoked, new DateTime(2026, 1, 1), revokedAt: new DateTime(2026, 2, 1));

            using var context = _database.CreateContext();
            var result = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Recent);

            Assert.That(result.Items.Select(i => i.Title), Is.EqualTo(new[] { shared.Title }));
            Assert.That(result.UnlockedCount, Is.EqualTo(1));
            Assert.That(result.TotalRewarded, Is.EqualTo(10));
            var userCount = await context.Profiles.CountAsync();
            Assert.That(result.Items.Single().RarityPercent, Is.EqualTo(100.0 / userCount).Within(0.01));
        }

        [Test]
        public async Task GetUnlockedAsync_WithLockedAchievements_ReturnsOnlyUnlocked()
        {
            var owned = AddAchievement("Owned", AchievementCategory.Reader);
            AddAchievement("Locked", AchievementCategory.Creator);
            AddAchievement("LockedHidden", AchievementCategory.Special, isHidden: true);
            Unlock(UserId, owned, new DateTime(2026, 1, 1));

            using var context = _database.CreateContext();
            var result = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Recent);

            Assert.That(result.Items.Select(i => i.Title), Is.EqualTo(new[] { owned.Title }));
            Assert.That(result.UnlockedCount, Is.EqualTo(1));
            Assert.That(result.Categories.Select(c => c.Category), Is.EqualTo(new[] { AchievementCategory.Reader }), "沒有解鎖的分類也不列出");
        }

        [Test]
        public async Task GetUnlockedAsync_WithOwnersAcrossUsers_ComputesRarityAndRarestFirst()
        {
            var common = AddAchievement("Common");
            var rare = AddAchievement("Rare");
            Unlock(UserId, common, new DateTime(2026, 1, 2));
            Unlock(OtherId, common, new DateTime(2026, 1, 2));
            Unlock(UserId, rare, new DateTime(2026, 1, 1));

            using var context = _database.CreateContext();
            var result = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Rarest);

            Assert.That(result.Items.Select(i => i.Title), Is.EqualTo(new[] { rare.Title, common.Title }));
            Assert.That(result.Items[0].RarityPercent, Is.EqualTo(50).Within(0.001));
            Assert.That(result.Items[1].RarityPercent, Is.EqualTo(100).Within(0.001));
            Assert.That(result.Rarest[0].Title, Is.EqualTo(rare.Title));
        }

        [Test]
        public async Task GetUnlockedAsync_WithCategory_FiltersItemsButKeepsTotals()
        {
            var reader = AddAchievement("Reader1", AchievementCategory.Reader);
            var creator = AddAchievement("Creator1", AchievementCategory.Creator);
            Unlock(UserId, reader, new DateTime(2026, 1, 1), rewardedCoins: 10);
            Unlock(UserId, creator, new DateTime(2026, 1, 2), rewardedCoins: 30);

            using var context = _database.CreateContext();
            var result = await CreateService(context).GetUnlockedAsync(UserId, AchievementCategory.Creator, AchievementSort.Recent);

            Assert.That(result.Items.Select(i => i.Title), Is.EqualTo(new[] { creator.Title }));
            Assert.That(result.UnlockedCount, Is.EqualTo(2));
            Assert.That(result.TotalRewarded, Is.EqualTo(40));
            Assert.That(result.Categories.Select(c => (c.Category, c.Count)), Is.EquivalentTo(new[] { (AchievementCategory.Reader, 1), (AchievementCategory.Creator, 1) }));
        }

        [Test]
        public async Task GetUnlockedAsync_SortByTier_HigherTierFirstThenRecent()
        {
            var bronze = AddAchievement("Bronze1", tier: AchievementTier.Bronze);
            var platinum = AddAchievement("Platinum1", tier: AchievementTier.Platinum);
            var gold = AddAchievement("Gold1", tier: AchievementTier.Gold);
            Unlock(UserId, bronze, new DateTime(2026, 3, 1));
            Unlock(UserId, platinum, new DateTime(2026, 1, 1));
            Unlock(UserId, gold, new DateTime(2026, 2, 1));

            using var context = _database.CreateContext();
            var byTier = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Tier);
            var byRecent = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Recent);

            Assert.That(byTier.Items.Select(i => i.Tier), Is.EqualTo(new[] { AchievementTier.Platinum, AchievementTier.Gold, AchievementTier.Bronze }));
            Assert.That(byRecent.Items.Select(i => i.Title), Is.EqualTo(new[] { bronze.Title, gold.Title, platinum.Title }));
        }

        [Test]
        public async Task GetUnlockedAsync_WhenNothingUnlocked_ReturnsEmpty()
        {
            AddAchievement("Locked");

            using var context = _database.CreateContext();
            var result = await CreateService(context).GetUnlockedAsync(UserId, null, AchievementSort.Recent);

            Assert.That(result.UnlockedCount, Is.Zero);
            Assert.That(result.Items, Is.Empty);
            Assert.That(result.Categories, Is.Empty);
        }

        [Test]
        public async Task TakePendingGiveawayAsync_WithUnreadNotification_ReturnsSummaryOnce()
        {
            var bronze = AddAchievement("Bronze1", tier: AchievementTier.Bronze);
            var gold = AddAchievement("Gold1", tier: AchievementTier.Gold);
            Unlock(UserId, bronze, new DateTime(2026, 1, 1), rewardedCoins: 10);
            Unlock(UserId, gold, new DateTime(2026, 1, 1), rewardedCoins: 100);
            AddGiveawayNotification(UserId);

            using (var context = _database.CreateContext())
            {
                var giveaway = await CreateService(context).TakePendingGiveawayAsync(UserId);

                Assert.That(giveaway, Is.Not.Null);
                Assert.That(giveaway!.UnlockedCount, Is.EqualTo(2));
                Assert.That(giveaway.TotalRewarded, Is.EqualTo(110));
                Assert.That(giveaway.Highlights.Select(h => h.Tier), Is.EqualTo(new[] { AchievementTier.Gold, AchievementTier.Bronze }));
            }

            using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).TakePendingGiveawayAsync(UserId), Is.Null, "看過一次就不再顯示");
                Assert.That(await context.Notifications.AllAsync(n => n.IsRead), Is.True);
            }
        }

        [Test]
        public async Task TakePendingGiveawayAsync_WithoutUnreadNotification_ReturnsNull()
        {
            var bronze = AddAchievement("Bronze1");
            Unlock(UserId, bronze, new DateTime(2026, 1, 1));
            AddGiveawayNotification(UserId, isRead: true);
            AddGiveawayNotification(OtherId);

            using var context = _database.CreateContext();
            var giveaway = await CreateService(context).TakePendingGiveawayAsync(UserId);

            Assert.That(giveaway, Is.Null);
            Assert.That(await context.Notifications.CountAsync(n => n.ProfileID == OtherId && !n.IsRead), Is.EqualTo(1), "不影響別人的通知");
        }

        [TestCase("fa-feather", "fa-feather")]
        [TestCase(null, UnlockedAchievementItem.DefaultIcon)]
        [TestCase("", UnlockedAchievementItem.DefaultIcon)]
        [TestCase("fas fa-book fa-spin", UnlockedAchievementItem.DefaultIcon)]
        [TestCase("fa-x\" onclick=\"", UnlockedAchievementItem.DefaultIcon)]
        public void NormalizeIcon_WithValue_ReturnsSingleIconOrDefault(string icon, string expected)
        {
            Assert.That(UnlockedAchievementItem.NormalizeIcon(icon), Is.EqualTo(expected));
        }

        [TestCase(0.04, "< 0.1%")]
        [TestCase(0.45, "0.5%")]
        [TestCase(5, "5%")]
        [TestCase(9.96, "10%")]
        [TestCase(12.4, "12%")]
        [TestCase(100, "100%")]
        public void FormatRarity_WithPercent_ReturnsDisplayText(double percent, string expected)
        {
            Assert.That(UnlockedAchievementItem.FormatRarity(percent), Is.EqualTo(expected));
        }
    }
}
