using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #258：定期清除過期的未驗證帳號
    /// </summary>
    [TestFixture]
    public class UnconfirmedUserPurgeServiceTests
    {
        private const string ExpiredId = "expired";
        private const string ConfirmedId = "confirmed";
        private const string RecentId = "recent";
        private const string WithProfileId = "with-profile";

        private static readonly DateTime Cutoff = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task PurgeAsync_ExpiredUnconfirmedUserWithoutProfile_DeletesUserAndIdentityRows()
        {
            using (var context = _database.CreateContext())
            {
                AddUser(context, ExpiredId, emailConfirmed: false, createdAt: Cutoff.AddDays(-1));
                context.Roles.Add(new IdentityRole { Id = "role", Name = "Member", NormalizedName = "MEMBER" });
                context.UserRoles.Add(new IdentityUserRole<string> { UserId = ExpiredId, RoleId = "role" });
                context.UserLogins.Add(new IdentityUserLogin<string> { UserId = ExpiredId, LoginProvider = "Google", ProviderKey = "key" });
                context.UserClaims.Add(new IdentityUserClaim<string> { UserId = ExpiredId, ClaimType = "type", ClaimValue = "value" });
                context.UserTokens.Add(new IdentityUserToken<string> { UserId = ExpiredId, LoginProvider = "Google", Name = "token", Value = "value" });
                await context.SaveChangesAsync();
            }

            UnconfirmedUserPurgeResult result;
            using (var context = _database.CreateContext())
            {
                result = await new UnconfirmedUserPurgeService(context).PurgeAsync(Cutoff, maxDeletions: 10);
            }

            using var verify = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(new UnconfirmedUserPurgeResult(1, 1, false)));
                Assert.That(verify.Users.Any(), Is.False);
                Assert.That(verify.UserRoles.Any(), Is.False);
                Assert.That(verify.UserLogins.Any(), Is.False);
                Assert.That(verify.UserClaims.Any(), Is.False);
                Assert.That(verify.UserTokens.Any(), Is.False);
                Assert.That(verify.Roles.Count(), Is.EqualTo(1), "角色本身不能被刪除");
            });
        }

        [Test]
        public async Task PurgeAsync_ConfirmedRecentOrWithProfile_KeepsUsers()
        {
            using (var context = _database.CreateContext())
            {
                AddUser(context, ExpiredId, emailConfirmed: false, createdAt: Cutoff.AddDays(-1));
                AddUser(context, ConfirmedId, emailConfirmed: true, createdAt: Cutoff.AddDays(-100));
                AddUser(context, RecentId, emailConfirmed: false, createdAt: Cutoff);
                AddUser(context, WithProfileId, emailConfirmed: false, createdAt: Cutoff.AddDays(-100));
                context.Profiles.Add(new Profile { ProfileID = WithProfileId, UserName = WithProfileId, SeqNo = 1 });
                await context.SaveChangesAsync();
            }

            UnconfirmedUserPurgeResult result;
            using (var context = _database.CreateContext())
            {
                result = await new UnconfirmedUserPurgeService(context).PurgeAsync(Cutoff, maxDeletions: 10);
            }

            using var verify = _database.CreateContext();
            var remaining = await verify.Users.Select(u => u.Id).OrderBy(id => id).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(new UnconfirmedUserPurgeResult(1, 1, false)));
                Assert.That(remaining, Is.EqualTo(new[] { ConfirmedId, RecentId, WithProfileId }));
            });
        }

        [Test]
        public async Task PurgeAsync_MoreThanOneBatch_DeletesAllCandidates()
        {
            var count = UnconfirmedUserPurgeService.BatchSize + 5;
            using (var context = _database.CreateContext())
            {
                for (int i = 0; i < count; i++)
                {
                    AddUser(context, $"bot-{i:D4}", emailConfirmed: false, createdAt: Cutoff.AddDays(-1));
                }
                await context.SaveChangesAsync();
            }

            UnconfirmedUserPurgeResult result;
            using (var context = _database.CreateContext())
            {
                result = await new UnconfirmedUserPurgeService(context).PurgeAsync(Cutoff, maxDeletions: count);
            }

            using var verify = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(new UnconfirmedUserPurgeResult(count, count, false)));
                Assert.That(verify.Users.Any(), Is.False);
            });
        }

        [Test]
        public async Task PurgeAsync_CandidatesOverLimit_DeletesNothing()
        {
            using (var context = _database.CreateContext())
            {
                for (int i = 0; i < 3; i++)
                {
                    AddUser(context, $"bot-{i}", emailConfirmed: false, createdAt: Cutoff.AddDays(-1));
                }
                await context.SaveChangesAsync();
            }

            UnconfirmedUserPurgeResult result;
            using (var context = _database.CreateContext())
            {
                result = await new UnconfirmedUserPurgeService(context).PurgeAsync(Cutoff, maxDeletions: 2);
            }

            using var verify = _database.CreateContext();
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(new UnconfirmedUserPurgeResult(3, 0, true)));
                Assert.That(verify.Users.Count(), Is.EqualTo(3));
            });
        }

        [Test]
        public void NewUser_WithoutCreatedAt_DefaultsToNow()
        {
            var before = DateTime.UtcNow;
            var user = new InvolverUser();

            Assert.That(user.CreatedAt, Is.InRange(before, DateTime.UtcNow));
        }

        [TestCase(null, true, Parameters.UnconfirmedUserRetentionDays)]
        [TestCase("", true, Parameters.UnconfirmedUserRetentionDays)]
        [TestCase("14", true, 14)]
        [TestCase("0", false, Parameters.UnconfirmedUserRetentionDays)]
        [TestCase("-3", false, Parameters.UnconfirmedUserRetentionDays)]
        [TestCase("abc", false, Parameters.UnconfirmedUserRetentionDays)]
        public void TryParseRetentionDays_WithSetting_ReturnsDays(string? value, bool expectedValid, int expectedDays)
        {
            var valid = UnconfirmedUserPurgeService.TryParseRetentionDays(value, out var days);

            Assert.Multiple(() =>
            {
                Assert.That(valid, Is.EqualTo(expectedValid));
                Assert.That(days, Is.EqualTo(expectedDays));
            });
        }

        /// <summary>
        /// 加入一個沒有 Profile 的帳號
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="id">帳號 ID，也當作使用者名稱</param>
        /// <param name="emailConfirmed">是否已驗證 Email</param>
        /// <param name="createdAt">註冊時間（UTC）</param>
        private static void AddUser(ApplicationDbContext context, string id, bool emailConfirmed, DateTime createdAt)
        {
            context.Users.Add(new InvolverUser
            {
                Id = id,
                UserName = id,
                NormalizedUserName = id.ToUpperInvariant(),
                Email = $"{id}@example.com",
                EmailConfirmed = emailConfirmed,
                CreatedAt = createdAt,
            });
        }
    }
}
