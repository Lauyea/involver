using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;

using Involver.Services;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class ProfileSetupServiceTests
    {
        private const string UserId = "7d1c2b9e-0a4f-4c55-9e7a-2f6b8c0d1e3a";

        private SqliteConnection _connection = null!;
        private DbContextOptions<ApplicationDbContext> _options = null!;

        [SetUp]
        public void SetUp()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            _options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection)
                .Options;

            using var context = CreateContext();
            context.Database.EnsureCreated();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = "newbie", Email = "newbie@example.com", PasswordHash = "hash", EmailConfirmed = true });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _connection?.Dispose();
        }

        [Test]
        public async Task EnsureProfileAsync_WhenNoProfile_CreatesProfileWithSignUpBonus()
        {
            using (var context = CreateContext())
            {
                var created = await CreateService(context).EnsureProfileAsync(await context.Users.SingleAsync());

                Assert.That(created, Is.True);
            }

            using (var context = CreateContext())
            {
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                Assert.That(profile.UserName, Is.EqualTo("newbie"));
                Assert.That(profile.VirtualCoins, Is.EqualTo(ProfileSetupService.SignUpBonus));
                Assert.That(profile.CanChangeUserName, Is.False);
                Assert.That(await context.CoinTransactions.CountAsync(t => t.ProfileId == UserId), Is.EqualTo(1));
            }
        }

        [Test]
        public async Task EnsureProfileAsync_WhenCalledTwice_DoesNotDuplicateProfileOrBonus()
        {
            using (var context = CreateContext())
            {
                var service = CreateService(context);
                var user = await context.Users.SingleAsync();

                Assert.That(await service.EnsureProfileAsync(user), Is.True);
                Assert.That(await service.EnsureProfileAsync(user), Is.False);
            }

            using (var context = CreateContext())
            {
                Assert.That(await context.Profiles.CountAsync(p => p.ProfileID == UserId), Is.EqualTo(1));
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                Assert.That(profile.VirtualCoins, Is.EqualTo(ProfileSetupService.SignUpBonus));
                Assert.That(await context.CoinTransactions.CountAsync(t => t.ProfileId == UserId), Is.EqualTo(1));
            }
        }

        [Test]
        public async Task EnsureProfileAsync_ForExternalLoginUser_AllowsUserNameChange()
        {
            using (var context = CreateContext())
            {
                var user = await context.Users.SingleAsync();
                user.PasswordHash = null;
                await context.SaveChangesAsync();

                await CreateService(context).EnsureProfileAsync(user);
            }

            using (var context = CreateContext())
            {
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                Assert.That(profile.CanChangeUserName, Is.True);
            }
        }

        [Test]
        public async Task EnsureProfileAsync_WhenAnotherRequestCreatesProfileFirst_ReturnsFalse()
        {
            using var database = CreateDatabaseWithUser();
            await using var context = database.CreateContextWithChangeBeforeTransaction(
                other => other.Profiles.Add(new Profile { ProfileID = UserId, UserName = "newbie" }));

            var created = await CreateService(context).EnsureProfileAsync(await context.Users.SingleAsync());

            Assert.That(created, Is.False);
            await using var check = database.CreateContext();
            Assert.That(await check.Profiles.CountAsync(), Is.EqualTo(1));
            Assert.That(await check.CoinTransactions.AnyAsync(), Is.False);
        }

        /// <summary>
        /// 用戶名和別人重複也是唯一鍵衝突，但這個帳號還是沒有 Profile，不能當成已經建立
        /// </summary>
        [Test]
        public async Task EnsureProfileAsync_WhenUserNameBelongsToAnotherProfile_Throws()
        {
            using var database = CreateDatabaseWithUser();
            await using (var other = database.CreateContext())
            {
                other.Users.Add(new InvolverUser { Id = "other", UserName = "other", Email = "other@example.com" });
                other.Profiles.Add(new Profile { ProfileID = "other", UserName = "newbie" });
                await other.SaveChangesAsync();
            }

            await using var context = database.CreateContext();
            var user = await context.Users.SingleAsync(u => u.Id == UserId);

            await Assert.ThatAsync(() => CreateService(context).EnsureProfileAsync(user), Throws.InstanceOf<DbUpdateException>());
            Assert.That(context.ChangeTracker.Entries<Profile>(), Is.Empty);
        }

        /// <summary>
        /// 建立有一個已驗證帳號、還沒有 Profile 的資料庫
        /// </summary>
        /// <returns>資料庫</returns>
        private static SqliteTestDatabase CreateDatabaseWithUser()
        {
            var database = new SqliteTestDatabase();
            using var context = database.CreateContext();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = "newbie", Email = "newbie@example.com", EmailConfirmed = true });
            context.SaveChanges();
            return database;
        }

        private ApplicationDbContext CreateContext() => new TestDbContext(_options);

        private static ProfileSetupService CreateService(ApplicationDbContext context)
        {
            return new ProfileSetupService(context, new CoinService(context), NullLogger<ProfileSetupService>.Instance);
        }

        /// <summary>
        /// 調整只有 SQL Server 支援的設定，讓模型可以在 SQLite 建立
        /// </summary>
        private class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                // SeqNo 在 SQL Server 由資料庫產生，測試中改由程式指定
                modelBuilder.Entity<Profile>().Property(p => p.SeqNo).ValueGeneratedNever();
                // SQLite 沒有 AT TIME ZONE
                modelBuilder.Entity<Article>().Property(a => a.CreateTime).HasDefaultValueSql("CURRENT_TIMESTAMP");
            }
        }
    }
}
