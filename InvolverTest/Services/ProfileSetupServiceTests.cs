using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;

using Involver.Services;
using Involver.Services.Profiles;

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
