using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Services;
using Involver.Services.Admin;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 成就補發與改版工具。成就一律用假名稱與假代碼
    /// </summary>
    [TestFixture]
    public class AchievementRevampServiceTests
    {
        private const string UserId = "user";
        private const string OtherId = "other";

        private static readonly DateTime Cutoff = new(2026, 1, 1);

        private SqliteTestDatabase _database = null!;
        private IAchievementService _achievementService = null!;
        private IAchievementMetricCalculator _calculator = null!;
        private INotificationSetter _notificationSetter = null!;
        private MemoryCache _cache = null!;
        private int _nextSeqNo = 1;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _achievementService = Substitute.For<IAchievementService>();
            _calculator = Substitute.For<IAchievementMetricCalculator>();
            _notificationSetter = Substitute.For<INotificationSetter>();
            _cache = new MemoryCache(new MemoryCacheOptions());
            AddProfiles(UserId, OtherId);
        }

        [TearDown]
        public void TearDown()
        {
            _cache.Dispose();
            _database.Dispose();
        }

        /// <summary>
        /// 建立待測的服務
        /// </summary>
        private AchievementRevampService CreateService(ApplicationDbContext context) =>
            new(context, _achievementService, _calculator, _notificationSetter, Substitute.For<IAdminAuditService>(), _cache);

        /// <summary>
        /// 新增使用者
        /// </summary>
        private void AddProfiles(params string[] ids)
        {
            using var context = _database.CreateContext();
            foreach (var id in ids)
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = _nextSeqNo++ });
            }
            context.SaveChanges();
        }

        /// <summary>
        /// 新增一個在分界時間建立的成就
        /// </summary>
        private Achievement AddAchievement(string code, AchievementMetric metric = AchievementMetric.CommentsPosted, int threshold = 1, AchievementCategory category = AchievementCategory.Community)
        {
            var achievement = new Achievement
            {
                Code = code,
                Title = $"名稱{code}",
                Metric = metric,
                Threshold = threshold,
                Category = category,
                Tier = AchievementTier.Bronze,
                CreatedAt = Cutoff,
                UpdatedAt = Cutoff,
            };

            using var context = _database.CreateContext();
            context.Achievements.Add(achievement);
            context.SaveChanges();
            return achievement;
        }

        /// <summary>
        /// 讓使用者在指定時間取得成就
        /// </summary>
        private void Own(string profileId, Achievement achievement, DateTime achieveDate, bool isRevoked = false)
        {
            using var context = _database.CreateContext();
            context.Set<ProfileAchievement>().Add(new ProfileAchievement { ProfileID = profileId, AchievementID = achievement.AchievementID, AchieveDate = achieveDate, RewardedCoins = 10, RevokedAt = isRevoked ? Cutoff.AddDays(20) : null });
            context.SaveChanges();
        }

        [Test]
        public async Task ResetAsync_WhenRevoked_KeepsRecord()
        {
            var revoked = AddAchievement("TestRevoked");
            Own(UserId, revoked, Cutoff.AddDays(-30), isRevoked: true);

            using var context = _database.CreateContext();
            Assert.That(await CreateService(context).GetResetPreviewAsync(), Is.Empty);
            Assert.That(await CreateService(context).ResetAsync([]), Is.Zero);
            Assert.That(await context.Set<ProfileAchievement>().IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter]).CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task RunBatchAsync_PreviewWhenRevoked_DoesNotCountAsUnlockOrStarter()
        {
            var starter = AddAchievement("TestStarter", category: AchievementCategory.Starter);
            AddAchievement("TestStarterSet", AchievementMetric.StarterSet, threshold: 1, category: AchievementCategory.Starter);
            Own(UserId, starter, Cutoff.AddDays(-1), isRevoked: true);
            Own(OtherId, starter, Cutoff.AddDays(1), isRevoked: true);
            _calculator.GetValueAsync(Arg.Any<string>(), AchievementMetric.CommentsPosted, Arg.Any<CancellationToken>()).Returns(3L);

            using var context = _database.CreateContext();
            var progress = await CreateService(context).RunBatchAsync(AchievementBatchMode.Preview, null, withReward: false, notify: false, after: null);

            Assert.That(progress.Unlocks, Is.Zero);
        }

        [Test]
        public async Task CreateGiveawayNotificationsAsync_WhenOnlyRevoked_DoesNotNotify()
        {
            Own(UserId, AddAchievement("TestRevoked"), Cutoff.AddDays(1), isRevoked: true);

            using var context = _database.CreateContext();
            Assert.That(await CreateService(context).CreateGiveawayNotificationsAsync(), Is.Zero);
        }

        [Test]
        public async Task ResetAsync_ClearsOnlyRecordsBeforeCutoffAndNotKept()
        {
            var old = AddAchievement("TestOld");
            var kept = AddAchievement("TestKept", AchievementMetric.BetaLogin);
            var recent = AddAchievement("TestRecent");
            Own(UserId, old, Cutoff.AddDays(-30));
            Own(UserId, kept, Cutoff.AddDays(-60));
            Own(UserId, recent, Cutoff.AddDays(10));

            using (var context = _database.CreateContext())
            {
                var preview = await CreateService(context).GetResetPreviewAsync();
                Assert.That(preview.Select(p => p.Row.Code), Is.EquivalentTo(new[] { "TestOld", "TestKept" }));

                Assert.That(await CreateService(context).ResetAsync([kept.AchievementID]), Is.EqualTo(1));
                Assert.That(await CreateService(context).ResetAsync([kept.AchievementID]), Is.Zero, "重複執行不再清除");
            }

            using (var context = _database.CreateContext())
            {
                var remaining = await context.Set<ProfileAchievement>().OrderBy(pa => pa.AchievementID).ToListAsync();
                Assert.That(remaining.Select(pa => pa.AchievementID), Is.EqualTo(new[] { kept.AchievementID, recent.AchievementID }));
                Assert.That(remaining[0].AchieveDate, Is.EqualTo(Cutoff.AddDays(-60)), "保留原本的取得日期");
            }
        }

        [Test]
        public async Task GetCutoffAsync_ReturnsEarliestCreatedAt()
        {
            AddAchievement("TestFirst");
            using (var context = _database.CreateContext())
            {
                context.Achievements.Add(new Achievement { Code = "TestLater", Title = "名稱", CreatedAt = Cutoff.AddMonths(1) });
                context.SaveChanges();
            }

            using var verify = _database.CreateContext();
            Assert.That(await CreateService(verify).GetCutoffAsync(), Is.EqualTo(Cutoff));
        }

        [Test]
        public async Task CreateGiveawayNotificationsAsync_CreatesOnceForOwnersOnly()
        {
            var achievement = AddAchievement("TestA");
            Own(UserId, achievement, Cutoff.AddDays(1));
            var noneKey = Involver.Services.Admin.AchievementGiveawayCache.NoneKey(_cache, UserId);

            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.CreateGiveawayNotificationsAsync(), Is.EqualTo(1));
            Assert.That(await service.CreateGiveawayNotificationsAsync(), Is.Zero, "重複執行不重複建立");
            Assert.That(await context.Notifications.Where(n => n.Type == NotificationType.AchievementGiveaway).Select(n => n.ProfileID).ToListAsync(), Is.EqualTo(new[] { UserId }));
            Assert.That(AchievementGiveawayCache.NoneKey(_cache, UserId), Is.Not.EqualTo(noneKey), "建立通知後舊的快取失效");
        }

        [Test]
        public async Task RunBatchAsync_Backfill_CountsUnlocksAndNotifies()
        {
            var toast = new Toast { Header = "名稱", Body = "說明", Award = 30, Tier = "silver", Icon = "fa-star" };
            _achievementService.BackfillAsync(UserId, null, true, Arg.Any<CancellationToken>()).Returns([toast]);
            _achievementService.BackfillAsync(OtherId, null, true, Arg.Any<CancellationToken>()).Returns(new List<Toast>());

            using var context = _database.CreateContext();
            var progress = await CreateService(context).RunBatchAsync(AchievementBatchMode.Backfill, null, withReward: true, notify: true, after: null);

            Assert.That(progress.Profiles, Is.EqualTo(2));
            Assert.That(progress.ProfilesWithUnlocks, Is.EqualTo(1));
            Assert.That(progress.Unlocks, Is.EqualTo(1));
            Assert.That(progress.Coins, Is.EqualTo(30));
            Assert.That(progress.IsDone, Is.True);
            await _notificationSetter.Received(1).ForAchievementsAsync(UserId, Arg.Any<List<Toast>>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RunBatchAsync_WithMoreProfilesThanBatch_ContinuesFromCursor()
        {
            var extra = Enumerable.Range(1, AchievementRevampService.BatchSize).Select(i => $"zz{i:D3}").ToArray();
            AddProfiles(extra);
            _achievementService.BackfillAsync(default!, default, default, default).ReturnsForAnyArgs(new List<Toast>());

            using var context = _database.CreateContext();
            var service = CreateService(context);
            var first = await service.RunBatchAsync(AchievementBatchMode.Backfill, null, withReward: true, notify: false, after: null);
            var second = await service.RunBatchAsync(AchievementBatchMode.Backfill, null, withReward: true, notify: false, after: first.NextCursor);

            Assert.That(first.Profiles, Is.EqualTo(AchievementRevampService.BatchSize));
            Assert.That(first.IsDone, Is.False);
            Assert.That(second.Profiles, Is.EqualTo(2));
            Assert.That(second.IsDone, Is.True);
            await _achievementService.ReceivedWithAnyArgs(AchievementRevampService.BatchSize + 2).BackfillAsync(default!, default, default, default);
        }

        [Test]
        public async Task RunBatchAsync_Preview_CountsWithoutWritingAndTreatsRecentAsOwned()
        {
            var starter = AddAchievement("TestStarter", category: AchievementCategory.Starter, threshold: 2);
            AddAchievement("TestTooHigh", threshold: 5);
            AddAchievement("TestStarterSet", AchievementMetric.StarterSet, threshold: 1, category: AchievementCategory.Starter);
            AddAchievement("TestBeta", AchievementMetric.BetaLogin);
            Own(UserId, starter, Cutoff.AddDays(1));
            _calculator.GetValueAsync(Arg.Any<string>(), AchievementMetric.CommentsPosted, Arg.Any<CancellationToken>()).Returns(3L);
            _calculator.GetValueAsync(Arg.Any<string>(), AchievementMetric.BetaLogin, Arg.Any<CancellationToken>()).Returns(1L);

            using var context = _database.CreateContext();
            var progress = await CreateService(context).RunBatchAsync(AchievementBatchMode.Preview, null, withReward: false, notify: false, after: null);

            // user：已擁有新手成就，只會再解鎖全收集；other：新手成就＋全收集。beta 成就不重新評估
            Assert.That(progress.Profiles, Is.EqualTo(2));
            Assert.That(progress.ProfilesWithUnlocks, Is.EqualTo(2));
            Assert.That(progress.Unlocks, Is.EqualTo(3));
            Assert.That(progress.Coins, Is.EqualTo(3 * Parameters.BronzeBadgeAward));
            Assert.That(await context.Set<ProfileAchievement>().CountAsync(), Is.EqualTo(1), "試算不寫入");
            await _achievementService.DidNotReceiveWithAnyArgs().BackfillAsync(default!, default, default, default);
        }
    }
}
