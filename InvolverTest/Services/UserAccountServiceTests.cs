using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.CharacterModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class UserAccountServiceTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string OtherId = "other";

        private SqliteConnection _connection = null!;
        private DbContextOptions<ApplicationDbContext> _options = null!;

        [SetUp]
        public async Task SetUp()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            _options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection)
                .Options;

            using var context = CreateContext();
            context.Database.EnsureCreated();

            var userManager = CreateUserManager(context);
            await userManager.CreateAsync(new InvolverUser { Id = UserId, UserName = "alice", Email = "alice@example.com", PhoneNumber = "0912345678" }, "Passw0rd!");
            await userManager.CreateAsync(new InvolverUser { Id = OtherId, UserName = "bob", Email = "bob@example.com" });
            await userManager.AddLoginAsync((await userManager.FindByIdAsync(UserId))!, new UserLoginInfo("Google", "google-key", "Google"));

            context.Profiles.Add(new Profile { ProfileID = UserId, UserName = "alice", SeqNo = 1, Introduction = "這是 alice 的自我介紹", ImageUrl = "https://example.com/a.png", CanChangeUserName = true });
            context.Profiles.Add(new Profile { ProfileID = OtherId, UserName = "bob", SeqNo = 2 });
            context.Articles.Add(new Article { ArticleID = 1, Title = "保留的文章", Content = "內容", ProfileID = UserId });
            context.Notifications.Add(new Notification { ProfileID = UserId, Title = "通知" });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _connection?.Dispose();
        }

        private ApplicationDbContext CreateContext() => new TestDbContext(_options);

        /// <summary>
        /// 調整只有 SQL Server 支援的設定，讓模型可以在 SQLite 建立
        /// </summary>
        private class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                modelBuilder.Entity<Profile>().Property(p => p.SeqNo).ValueGeneratedNever();
                modelBuilder.Entity<ProfileAchievement>().Property(p => p.SeqNo).ValueGeneratedNever();
                modelBuilder.Entity<ProfileAchievement>().HasIndex(p => p.SeqNo).IsUnique(false);
                modelBuilder.Entity<Article>().Property(a => a.CreateTime).HasDefaultValueSql("CURRENT_TIMESTAMP");
            }
        }

        /// <summary>
        /// 建立與 Program.cs 相同用戶名與 Email 規則的 UserManager
        /// </summary>
        private static UserManager<InvolverUser> CreateUserManager(ApplicationDbContext context)
        {
            var options = new IdentityOptions();
            options.User.RequireUniqueEmail = true;
            options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+";

            return new UserManager<InvolverUser>(
                new UserStore<InvolverUser>(context),
                Options.Create(options),
                new PasswordHasher<InvolverUser>(),
                [new UserValidator<InvolverUser>()],
                [new PasswordValidator<InvolverUser>()],
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                NullLogger<UserManager<InvolverUser>>.Instance);
        }

        [Test]
        public async Task ChangeUserNameAsync_WithNewName_UpdatesBothTables()
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                var service = new UserAccountService(context, userManager);

                var error = await service.ChangeUserNameAsync((await userManager.FindByIdAsync(UserId))!, "alice2");

                Assert.That(error, Is.Null);
            }

            using (var context = CreateContext())
            {
                var user = await context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId);
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                Assert.That(user.UserName, Is.EqualTo("alice2"));
                Assert.That(profile.UserName, Is.EqualTo("alice2"));
                Assert.That(profile.CanChangeUserName, Is.False);
            }
        }

        [Test]
        public async Task ChangeUserNameAsync_WithTooLongName_ReturnsErrorAndChangesNothing()
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                var service = new UserAccountService(context, userManager);

                var error = await service.ChangeUserNameAsync((await userManager.FindByIdAsync(UserId))!, new string('a', Parameters.UserNameLength + 1));

                Assert.That(error, Is.EqualTo(UserAccountService.UserNameTooLongMessage));
            }

            using (var context = CreateContext())
            {
                Assert.That(await context.Users.Where(u => u.Id == UserId).Select(u => u.UserName).SingleAsync(), Is.EqualTo("alice"));
            }
        }

        [Test]
        public async Task ChangeUserNameAsync_WhenNameTaken_ReturnsErrorAndChangesNothing()
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                var service = new UserAccountService(context, userManager);

                var error = await service.ChangeUserNameAsync((await userManager.FindByIdAsync(UserId))!, "bob");

                Assert.That(error, Is.Not.Null);
            }

            using (var context = CreateContext())
            {
                Assert.That((await context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId)).UserName, Is.EqualTo("alice"));
                Assert.That((await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId)).UserName, Is.EqualTo("alice"));
            }
        }

        [TestCase("deleted-abc")]
        [TestCase("DELETED-abc")]
        public async Task ChangeUserNameAsync_WithReservedName_ReturnsErrorAndChangesNothing(string newUserName)
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                var service = new UserAccountService(context, userManager);

                var error = await service.ChangeUserNameAsync((await userManager.FindByIdAsync(UserId))!, newUserName);

                Assert.That(error, Is.EqualTo(UserAccountService.ReservedUserNameMessage));
            }

            using (var context = CreateContext())
            {
                Assert.That((await context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId)).UserName, Is.EqualTo("alice"));
            }
        }

        /// <summary>
        /// 依序使用前 12 碼、完整 ID；兩個都有人用時改用隨機值
        /// </summary>
        [TestCase(new[] { "deleted-3c83f9c4e435" }, "^deleted-3c83f9c4e4354f92afd5926cf8ee0ffa$")]
        [TestCase(new[] { "DELETED-3C83F9C4E435", "deleted-3c83f9c4e4354f92afd5926cf8ee0ffa" }, "^deleted-[0-9a-f]{32}$")]
        public async Task AnonymizeAsync_WhenAnonymousNameIsTaken_UsesAnotherName(string[] takenNames, string expectedPattern)
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                foreach (var name in takenNames)
                {
                    var created = await userManager.CreateAsync(new InvolverUser { UserName = name, Email = $"{name}@example.com" });
                    Assert.That(created.Succeeded, Is.True);
                }
            }

            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                await new UserAccountService(context, userManager).AnonymizeAsync((await userManager.FindByIdAsync(UserId))!);
            }

            using (var context = CreateContext())
            {
                var user = await context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId);
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                Assert.That(user.UserName, Does.Match(expectedPattern));
                Assert.That(takenNames, Does.Not.Contain(user.UserName));
                Assert.That(profile.UserName, Is.EqualTo(user.UserName));
                Assert.That(user.PasswordHash, Is.Null);
            }
        }

        [Test]
        public async Task AnonymizeAsync_WithExistingUser_ClearsPersonalDataAndKeepsContent()
        {
            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                var service = new UserAccountService(context, userManager);

                await service.AnonymizeAsync((await userManager.FindByIdAsync(UserId))!);
            }

            using (var context = CreateContext())
            {
                var user = await context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId);
                var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == UserId);
                var expectedName = UserAccountService.DeletedUserNamePrefix + "3c83f9c4e435";

                Assert.That(user.UserName, Is.EqualTo(expectedName));
                Assert.That(user.Email, Does.EndWith("@" + UserAccountService.DeletedEmailDomain));
                Assert.That(user.PasswordHash, Is.Null);
                Assert.That(user.PhoneNumber, Is.Null);
                Assert.That(user.LockoutEnd, Is.EqualTo(DateTimeOffset.MaxValue));
                Assert.That(await context.UserLogins.AnyAsync(l => l.UserId == UserId), Is.False);

                Assert.That(profile.UserName, Is.EqualTo(expectedName));
                Assert.That(profile.Introduction, Is.Null);
                Assert.That(profile.ImageUrl, Is.Null);
                Assert.That(await context.Notifications.AnyAsync(n => n.ProfileID == UserId), Is.False);

                // 作品保留
                Assert.That(await context.Articles.AnyAsync(a => a.ProfileID == UserId), Is.True);
                // 別人不受影響
                Assert.That((await context.Profiles.AsNoTracking().SingleAsync(p => p.ProfileID == OtherId)).UserName, Is.EqualTo("bob"));
            }
        }

        [Test]
        public async Task AnonymizeAsync_WithListsAndLikes_RemovesOnlyThatUsersListsAndLikes()
        {
            using (var context = CreateContext())
            {
                var mine = new ContentList { ProfileId = UserId, Kind = ContentListKind.WatchLater, Title = "稍後觀看" };
                var others = new ContentList { ProfileId = OtherId, Kind = ContentListKind.Custom, Title = "bob 的清單" };
                mine.Items = [new ContentListItem { ArticleId = 1 }];
                others.Items = [new ContentListItem { ArticleId = 1 }];
                context.ContentLists.AddRange(mine, others);
                context.ContentLikes.Add(new ContentLike { ProfileId = UserId, ArticleId = 1 });
                context.ContentLikes.Add(new ContentLike { ProfileId = OtherId, ArticleId = 1 });
                await context.SaveChangesAsync();
            }

            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                await new UserAccountService(context, userManager).AnonymizeAsync((await userManager.FindByIdAsync(UserId))!);
            }

            using (var context = CreateContext())
            {
                Assert.Multiple(async () =>
                {
                    Assert.That(await context.ContentLists.AnyAsync(l => l.ProfileId == UserId), Is.False);
                    Assert.That(await context.ContentLikes.AnyAsync(l => l.ProfileId == UserId), Is.False);
                    Assert.That(await context.ContentLists.CountAsync(l => l.ProfileId == OtherId), Is.EqualTo(1));
                    Assert.That(await context.ContentListItems.CountAsync(), Is.EqualTo(1));
                    Assert.That(await context.ContentLikes.CountAsync(l => l.ProfileId == OtherId), Is.EqualTo(1));
                });
            }
        }

        [Test]
        public async Task AnonymizeAsync_WithCharacterSubmissions_KeepsOnlyAdoptedOnes()
        {
            using (var context = CreateContext())
            {
                var series = new Series { ProfileId = OtherId, Title = "系列", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
                context.Series.Add(series);
                await context.SaveChangesAsync();
                context.Novels.Add(new Novel { NovelID = 1, Title = "支線", Introduction = "介紹介紹介紹", ProfileID = OtherId, SeriesId = series.SeriesId, SeriesRole = NovelSeriesRole.CanonSideStory });
                var recruitment = new CharacterRecruitment { NovelId = 1, Needs = "嚮導", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                recruitment.Submissions =
                [
                    new CharacterSubmission { ProfileId = UserId, CharacterName = "採用的", ValuesJson = "[]", Status = CharacterSubmissionStatus.Adopted, CreatedAt = DateTime.UtcNow },
                    new CharacterSubmission { ProfileId = UserId, CharacterName = "等待中", ValuesJson = "[]", Status = CharacterSubmissionStatus.Pending, CreatedAt = DateTime.UtcNow },
                    new CharacterSubmission { ProfileId = UserId, CharacterName = "退回的", ValuesJson = "[]", Status = CharacterSubmissionStatus.Returned, CreatedAt = DateTime.UtcNow },
                ];
                context.CharacterRecruitments.Add(recruitment);
                await context.SaveChangesAsync();
            }

            using (var context = CreateContext())
            {
                var userManager = CreateUserManager(context);
                await new UserAccountService(context, userManager).AnonymizeAsync((await userManager.FindByIdAsync(UserId))!);
            }

            using (var context = CreateContext())
            {
                var names = await context.CharacterSubmissions.Select(s => s.CharacterName).ToListAsync();
                Assert.That(names, Is.EqualTo(new[] { "採用的" }));
            }
        }

        [Test]
        public async Task SaveChanges_WhenProfileHasNoUser_ThrowsDbUpdateException()
        {
            using var context = CreateContext();
            context.Profiles.Add(new Profile { ProfileID = "no-user", UserName = "nouser", SeqNo = 3 });

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }
    }
}