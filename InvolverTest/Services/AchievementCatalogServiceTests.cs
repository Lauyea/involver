using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Models.ViewModels;
using Involver.Services;
using Involver.Services.Admin;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 後台的成就管理與 JSON 匯入匯出。成就一律用假名稱與假代碼
    /// </summary>
    [TestFixture]
    public class AchievementCatalogServiceTests
    {
        private const string UserId = "user";
        private const string UserName = "測試用戶";

        private SqliteTestDatabase _database = null!;
        private IAchievementService _achievementService = null!;
        private INotificationSetter _notificationSetter = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _achievementService = Substitute.For<IAchievementService>();
            _notificationSetter = Substitute.For<INotificationSetter>();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = UserName });
            context.Profiles.Add(new Profile { ProfileID = UserId, UserName = UserName, SeqNo = 1 });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        /// <summary>
        /// 建立待測的服務
        /// </summary>
        private AchievementCatalogService CreateService(ApplicationDbContext context) =>
            new(context, _achievementService, _notificationSetter, Substitute.For<IAdminAuditService>());

        /// <summary>
        /// 一個合法的成就定義
        /// </summary>
        private static AchievementDefinition Definition(string code = "TestBronze1", string metric = nameof(AchievementMetric.CommentsPosted), int? threshold = 3) => new()
        {
            Code = code,
            Title = $"名稱{code}",
            Description = $"說明{code}",
            Category = nameof(AchievementCategory.Community),
            Tier = nameof(AchievementTier.Bronze),
            Icon = "fa-star",
            Metric = metric,
            Threshold = threshold,
            SortOrder = 10,
        };

        /// <summary>
        /// 直接新增一個成就
        /// </summary>
        private Achievement AddAchievement(string code, int threshold = 3, bool isActive = true)
        {
            var achievement = new Achievement
            {
                Code = code,
                Title = $"名稱{code}",
                Content = $"說明{code}",
                Category = AchievementCategory.Community,
                Tier = AchievementTier.Bronze,
                Icon = "fa-star",
                Metric = AchievementMetric.CommentsPosted,
                Threshold = threshold,
                IsActive = isActive,
                SortOrder = 10,
            };

            using var context = _database.CreateContext();
            context.Achievements.Add(achievement);
            context.SaveChanges();
            return achievement;
        }

        /// <summary>
        /// 讓使用者擁有成就
        /// </summary>
        private void Own(Achievement achievement)
        {
            using var context = _database.CreateContext();
            context.Set<ProfileAchievement>().Add(new ProfileAchievement { ProfileID = UserId, AchievementID = achievement.AchievementID, RewardedCoins = 10 });
            context.SaveChanges();
        }

        /// <summary>
        /// 把定義包成 JSON 檔
        /// </summary>
        private static string ToJson(params object[] achievements) =>
            System.Text.Json.JsonSerializer.Serialize(new { version = 1, achievements });

        [Test]
        public void Validate_WithManualMetric_IgnoresThreshold()
        {
            var (values, errors) = AchievementCatalogService.Validate(Definition(metric: nameof(AchievementMetric.Manual), threshold: null));

            Assert.That(errors, Is.Empty);
            Assert.That(values!.Threshold, Is.Zero);
        }

        [TestCase("code")]
        [TestCase("title")]
        [TestCase("description")]
        [TestCase("category")]
        [TestCase("tier")]
        [TestCase("metric")]
        [TestCase("threshold")]
        [TestCase("icon")]
        [TestCase("reward")]
        public void Validate_WithInvalidField_ReturnsError(string field)
        {
            var definition = Definition();
            switch (field)
            {
                case "code": definition.Code = "bad-code"; break;
                case "title": definition.Title = " "; break;
                case "description": definition.Description = new string('字', 129); break;
                case "category": definition.Category = "Unknown"; break;
                case "tier": definition.Tier = "1"; break;
                case "metric": definition.Metric = "CommentsPosted,VotesCast"; break;
                case "threshold": definition.Threshold = 0; break;
                case "icon": definition.Icon = "fas fa-star"; break;
                case "reward": definition.Reward = -1; break;
            }

            var (values, errors) = AchievementCatalogService.Validate(definition);

            Assert.That(values, Is.Null);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [TestCase(AchievementMetric.Manual, 0, "管理員頒發")]
        [TestCase(AchievementMetric.ProfileIntroduction, 1, "填寫自我介紹")]
        [TestCase(AchievementMetric.CommentsPosted, 1000, "留言數 ≥ 1,000")]
        public void DescribeCondition_WithMetric_ReturnsText(AchievementMetric metric, int threshold, string expected)
        {
            Assert.That(AchievementCatalogService.DescribeCondition(metric, threshold), Is.EqualTo(expected));
        }

        [Test]
        public async Task CreateAsync_WithDuplicateCode_ReturnsError()
        {
            AddAchievement("TestBronze1");

            using var context = _database.CreateContext();
            var (achievement, errors) = await CreateService(context).CreateAsync(Definition("TestBronze1"));

            Assert.That(achievement, Is.Null);
            Assert.That(errors, Is.Not.Empty);
        }

        [Test]
        public async Task CreateAsync_WithValidDefinition_SavesAchievement()
        {
            using (var context = _database.CreateContext())
            {
                var (achievement, errors) = await CreateService(context).CreateAsync(Definition("TestBronze1"));
                Assert.That(errors, Is.Empty);
                Assert.That(achievement, Is.Not.Null);
            }

            using (var context = _database.CreateContext())
            {
                var saved = await context.Achievements.SingleAsync();
                Assert.That(saved.Code, Is.EqualTo("TestBronze1"));
                Assert.That(saved.Threshold, Is.EqualTo(3));
                Assert.That(saved.CreatedAt, Is.Not.EqualTo(default(DateTime)));
            }
        }

        [Test]
        public async Task UpdateAsync_WithDifferentCode_KeepsOriginalCode()
        {
            var existing = AddAchievement("TestBronze1");
            var definition = Definition("Renamed", threshold: 9);

            using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).UpdateAsync(existing.AchievementID, definition), Is.Empty);
            }

            using (var context = _database.CreateContext())
            {
                var saved = await context.Achievements.SingleAsync();
                Assert.That(saved.Code, Is.EqualTo("TestBronze1"));
                Assert.That(saved.Threshold, Is.EqualTo(9));
            }
        }

        [Test]
        public async Task DeleteAsync_WhenOwned_ReturnsErrorAndKeepsAchievement()
        {
            var owned = AddAchievement("TestBronze1");
            Own(owned);

            using var context = _database.CreateContext();
            var error = await CreateService(context).DeleteAsync(owned.AchievementID);

            Assert.That(error, Is.Not.Null);
            Assert.That(await context.Achievements.CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task DeleteAsync_WhenNotOwned_DeletesAchievement()
        {
            var unowned = AddAchievement("TestBronze1");

            using var context = _database.CreateContext();
            var error = await CreateService(context).DeleteAsync(unowned.AchievementID);

            Assert.That(error, Is.Null);
            Assert.That(await context.Achievements.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task GrantAsync_WithUserName_GrantsAndNotifies()
        {
            var achievement = AddAchievement("TestBronze1");
            var toast = new Toast { Header = "名稱", Body = "說明", Award = 10, Tier = "bronze", Icon = "fa-star" };
            _achievementService.GrantAsync(UserId, achievement.AchievementID, true, Arg.Any<CancellationToken>()).Returns(toast);

            using var context = _database.CreateContext();
            var error = await CreateService(context).GrantAsync(achievement.AchievementID, $" {UserName} ", withReward: true);

            Assert.That(error, Is.Null);
            await _notificationSetter.Received(1).ForAchievementsAsync(UserId, Arg.Is<List<Toast>>(t => t.Single() == toast), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task GrantAsync_WhenAlreadyOwnedOrUnknownUser_ReturnsError()
        {
            var achievement = AddAchievement("TestBronze1");
            _achievementService.GrantAsync(UserId, achievement.AchievementID, true, Arg.Any<CancellationToken>()).Returns((Toast?)null);

            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.GrantAsync(achievement.AchievementID, UserId, withReward: true), Is.Not.Null);
            Assert.That(await service.GrantAsync(achievement.AchievementID, "nobody", withReward: true), Is.Not.Null);
            await _notificationSetter.DidNotReceiveWithAnyArgs().ForAchievementsAsync(default!, default!, default);
        }

        [Test]
        public async Task RevokeAsync_WhenOwned_MarksRevokedAndKeepsRecord()
        {
            var owned = AddAchievement("TestBronze1");
            Own(owned);

            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.RevokeAsync(owned.AchievementID, UserId), Is.True);
            Assert.That(await service.RevokeAsync(owned.AchievementID, UserId), Is.False);
            Assert.That(await context.Set<ProfileAchievement>().CountAsync(), Is.Zero);

            var record = await context.Set<ProfileAchievement>()
                .IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter])
                .AsNoTracking()
                .SingleAsync();
            Assert.That(record.RevokedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
            Assert.That(record.RewardedCoins, Is.EqualTo(10));
            Assert.That((await service.GetListAsync(null, AchievementStatusFilter.All, null)).Single().OwnerCount, Is.Zero);
        }

        [Test]
        public async Task DeleteAsync_WhenOnlyRevokedRecords_DeletesAchievementAndRecords()
        {
            var achievement = AddAchievement("TestBronze1");
            Own(achievement);

            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.RevokeAsync(achievement.AchievementID, UserId);

            Assert.That(await service.DeleteAsync(achievement.AchievementID), Is.Null);
            Assert.That(await context.Achievements.CountAsync(), Is.Zero);
            Assert.That(await context.Set<ProfileAchievement>().IgnoreQueryFilters([ProfileAchievement.NotRevokedFilter]).CountAsync(), Is.Zero);
        }

        [Test]
        public async Task PreviewImportAsync_WithMixedFile_ClassifiesEachEntry()
        {
            AddAchievement("TestChanged", threshold: 3);
            AddAchievement("TestSame", threshold: 3);
            AddAchievement("TestMissing");

            var json = ToJson(
                Definition("TestChanged", threshold: 5),
                Definition("TestSame", threshold: 3),
                Definition("TestNew"),
                Definition("TestNew"),
                new { code = "TestBad", title = "名稱", category = "Community", tier = "Bronze", metric = "NoSuchMetric", threshold = 1 });

            using var context = _database.CreateContext();
            var preview = await CreateService(context).PreviewImportAsync(json);

            Assert.That(preview.FileError, Is.Null);
            Assert.That(preview.Created.Select(c => c.Code), Is.EqualTo(new[] { "TestNew" }));
            Assert.That(preview.Updated.Single().Code, Is.EqualTo("TestChanged"));
            Assert.That(preview.Updated.Single().Changes, Is.EqualTo(new[] { "門檻：3 → 5" }));
            Assert.That(preview.UnchangedCount, Is.EqualTo(1));
            Assert.That(preview.Errors.Select(e => e.Position), Is.EqualTo(new[] { 4, 5 }), "重複的代碼與不認得的條件");
            Assert.That(preview.MissingCodes, Is.EqualTo(new[] { "TestMissing" }));
            Assert.That(preview.CanImport, Is.False);
        }

        [TestCase("not json")]
        [TestCase("{\"version\": 2, \"achievements\": [{\"code\": \"TestA\"}]}")]
        [TestCase("{\"version\": 1, \"achievements\": []}")]
        [TestCase("{\"version\": 1, \"achievements\": null}")]
        [TestCase("")]
        public async Task PreviewImportAsync_WithUnreadableFile_ReturnsFileError(string json)
        {
            using var context = _database.CreateContext();
            var preview = await CreateService(context).PreviewImportAsync(json);

            Assert.That(preview.FileError, Is.Not.Null);
            Assert.That(preview.CanImport, Is.False);
        }

        [Test]
        public async Task ImportAsync_WithErrors_WritesNothing()
        {
            var json = ToJson(Definition("TestNew"), Definition("bad-code"));

            using var context = _database.CreateContext();
            var (result, preview) = await CreateService(context).ImportAsync(json, removeMissing: false);

            Assert.That(result, Is.Null);
            Assert.That(preview.Errors, Has.Count.EqualTo(1));
            Assert.That(await context.Achievements.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task ImportAsync_WithRemoveMissing_DeletesUnownedAndDeactivatesOwned()
        {
            AddAchievement("TestKept", threshold: 3);
            AddAchievement("TestUnowned");
            var owned = AddAchievement("TestOwned");
            Own(owned);
            var json = ToJson(Definition("TestKept", threshold: 4), Definition("TestNew"));

            using (var context = _database.CreateContext())
            {
                var (result, _) = await CreateService(context).ImportAsync(json, removeMissing: true);
                Assert.That(result, Is.EqualTo(new AchievementImportResult(Created: 1, Updated: 1, Deleted: 1, Deactivated: 1)));
            }

            using (var context = _database.CreateContext())
            {
                var achievements = await context.Achievements.OrderBy(a => a.Code).ToListAsync();
                Assert.That(achievements.Select(a => a.Code), Is.EqualTo(new[] { "TestKept", "TestNew", "TestOwned" }));
                Assert.That(achievements.Single(a => a.Code == "TestKept").Threshold, Is.EqualTo(4));
                Assert.That(achievements.Single(a => a.Code == "TestOwned").IsActive, Is.False);
            }
        }

        [Test]
        public async Task ImportAsync_WithoutRemoveMissing_KeepsOtherAchievements()
        {
            AddAchievement("TestOther");

            using var context = _database.CreateContext();
            var (result, _) = await CreateService(context).ImportAsync(ToJson(Definition("TestNew")), removeMissing: false);

            Assert.That(result, Is.EqualTo(new AchievementImportResult(1, 0, 0, 0)));
            Assert.That(await context.Achievements.CountAsync(), Is.EqualTo(2));
        }

        [Test]
        public async Task ExportAsync_ThenPreview_ReportsEverythingUnchanged()
        {
            AddAchievement("TestA");
            AddAchievement("TestB", isActive: false);
            using (var context = _database.CreateContext())
            {
                context.Achievements.Add(new Achievement { Code = "TestManual", Title = "名稱", Metric = AchievementMetric.Manual, Reward = 55 });
                context.SaveChanges();
            }

            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                var json = await service.ExportAsync();
                var preview = await service.PreviewImportAsync(json);

                Assert.That(json, Does.Contain("\"title\": \"名稱TestA\""), "中文不跳脫");
                Assert.That(preview.Errors, Is.Empty);
                Assert.That(preview.UnchangedCount, Is.EqualTo(3));
                Assert.That(preview.Created, Is.Empty);
                Assert.That(preview.Updated, Is.Empty);
            }
        }
    }
}
