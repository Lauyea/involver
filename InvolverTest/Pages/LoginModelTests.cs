using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity;
using Involver.Areas.Identity.Pages.Account;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages
{
    /// <summary>
    /// 登入頁的失敗鎖定
    /// </summary>
    [TestFixture]
    public class LoginModelTests
    {
        private const string UserName = "member";
        private const int MaxFailedAttempts = 3;
        private const int LockoutMinutes = 7;

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();

            await using var context = _database.CreateContext();
            var result = await CreateUserManager(context).CreateAsync(new InvolverUser { UserName = UserName, Email = "member@example.test" }, _password);
            Assert.That(result.Succeeded, Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OnPostAsync_WhenFailuresReachLimit_LocksAccount()
        {
            for (var i = 1; i < MaxFailedAttempts; i++)
            {
                await LoginAsync(UserName, "wrong");
            }
            Assert.That((await GetUserAsync()).LockoutEnd, Is.Null);

            await LoginAsync(UserName, "wrong");

            Assert.That((await GetUserAsync()).LockoutEnd, Is.GreaterThan(DateTimeOffset.UtcNow));
        }

        [Test]
        public async Task OnPostAsync_WhenLockedOut_RejectsCorrectPasswordAndExplainsLockout()
        {
            await LockAsync();

            var (result, message) = await LoginAsync(UserName, _password);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(message, Does.Contain($"{MaxFailedAttempts} 次").And.Contain($"{LockoutMinutes} 分鐘"));
        }

        [Test]
        public async Task OnPostAsync_WhenLoginFails_ShowsSameMessageForLockedAndUnknownAccounts()
        {
            var (_, wrongPasswordMessage) = await LoginAsync(UserName, "wrong");
            var (_, unknownAccountMessage) = await LoginAsync("nobody", "wrong");
            await LockAsync();
            var (_, lockedMessage) = await LoginAsync(UserName, "wrong");

            Assert.That(unknownAccountMessage, Is.EqualTo(wrongPasswordMessage));
            Assert.That(lockedMessage, Is.EqualTo(wrongPasswordMessage));
        }

        [Test]
        public async Task OnPostAsync_WhenEmailIsUnconfirmed_ExplainsOnlyWithCorrectPassword()
        {
            await LoginAsync(UserName, "wrong", requireConfirmedAccount: true);
            var (_, wrongPasswordMessage) = await LoginAsync(UserName, "wrong", requireConfirmedAccount: true);
            var (_, unknownAccountMessage) = await LoginAsync("nobody", "wrong", requireConfirmedAccount: true);
            var (_, correctPasswordMessage) = await LoginAsync(UserName, _password, requireConfirmedAccount: true);

            Assert.That(wrongPasswordMessage, Is.EqualTo(unknownAccountMessage));
            Assert.That(correctPasswordMessage, Does.Contain("還沒有完成 Email 驗證"));
            Assert.That((await GetUserAsync()).AccessFailedCount, Is.Zero);
        }

        [Test]
        public async Task OnPostAsync_WhenEmailIsUnconfirmed_LocksAfterFailuresReachLimit()
        {
            for (var i = 0; i < MaxFailedAttempts; i++)
            {
                await LoginAsync(UserName, "wrong", requireConfirmedAccount: true);
            }

            var (_, message) = await LoginAsync(UserName, _password, requireConfirmedAccount: true);

            Assert.That((await GetUserAsync()).LockoutEnd, Is.GreaterThan(DateTimeOffset.UtcNow));
            Assert.That(message, Does.Contain($"{LockoutMinutes} 分鐘").And.Not.Contain("Email"));
        }

        [TestCase(null, null)]
        [TestCase(LoginNotice.SignInExpired, "已經失效")]
        [TestCase(LoginNotice.LockedOut, "7 分鐘")]
        public async Task OnGetAsync_WithNotice_ExplainsWhyMemberWasSignedOut(LoginNotice? notice, string? expected)
        {
            using var browser = new IdentityTestBrowser(_database, options => options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(LockoutMinutes));

            var message = await browser.SendAsync(async r =>
            {
                var page = r.Attach(new LoginModel(
                    r.SignInManager,
                    NullLogger<LoginModel>.Instance,
                    r.Context,
                    Substitute.For<IAchievementService>(),
                    Substitute.For<IMissionService>(),
                    Substitute.For<IWebHostEnvironment>()));
                await page.OnGetAsync("/", notice);
                return page.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).SingleOrDefault();
            });

            Assert.That(message, expected == null ? Is.Null : Does.Contain(expected));
        }

        /// <summary>
        /// 連續輸錯密碼，直到帳號被鎖定
        /// </summary>
        private async Task LockAsync()
        {
            for (var i = 0; i < MaxFailedAttempts; i++)
            {
                await LoginAsync(UserName, "wrong");
            }
            Assert.That((await GetUserAsync()).LockoutEnd, Is.GreaterThan(DateTimeOffset.UtcNow));
        }

        /// <summary>
        /// 送出登入表單
        /// </summary>
        /// <param name="userName">用戶名</param>
        /// <param name="password">密碼</param>
        /// <param name="requireConfirmedAccount">是否要驗證過 Email 才能登入；測試帳號沒有驗證</param>
        /// <returns>頁面的回應，以及顯示的錯誤訊息</returns>
        private async Task<(IActionResult Result, string? Message)> LoginAsync(string userName, string password, bool requireConfirmedAccount = false)
        {
            // 每次都用新的 DbContext，和每個請求一樣
            await using var context = _database.CreateContext();
            var httpContext = new DefaultHttpContext();
            var schemes = Substitute.For<IAuthenticationSchemeProvider>();
            schemes.GetAllSchemesAsync().Returns([]);
            var userManager = CreateUserManager(context);
            var options = CreateOptions();
            options.Value.SignIn.RequireConfirmedAccount = requireConfirmedAccount;
            var signInManager = new SignInManager<InvolverUser>(
                userManager,
                new HttpContextAccessor { HttpContext = httpContext },
                Substitute.For<IUserClaimsPrincipalFactory<InvolverUser>>(),
                options,
                NullLogger<SignInManager<InvolverUser>>.Instance,
                schemes,
                new DefaultUserConfirmation<InvolverUser>());

            var page = new LoginModel(
                signInManager,
                NullLogger<LoginModel>.Instance,
                context,
                Substitute.For<IAchievementService>(),
                Substitute.For<IMissionService>(),
                Substitute.For<IWebHostEnvironment>())
            {
                Input = new LoginModel.InputModel { Username = userName, Password = password },
                PageContext = new PageContext { HttpContext = httpContext },
                Url = Substitute.For<IUrlHelper>()
            };

            var result = await page.OnPostAsync("/");
            var message = page.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).SingleOrDefault();
            return (result, message);
        }

        /// <summary>
        /// 讀出資料庫裡的帳號
        /// </summary>
        /// <returns>帳號</returns>
        private async Task<InvolverUser> GetUserAsync()
        {
            await using var context = _database.CreateContext();
            return await context.Users.AsNoTracking().SingleAsync(u => u.UserName == UserName);
        }

        /// <summary>
        /// 測試用的鎖定設定，數字和 Program.cs 不同，才看得出說明是從設定讀的
        /// </summary>
        /// <returns>Identity 設定</returns>
        private static IOptions<IdentityOptions> CreateOptions()
        {
            var options = new IdentityOptions();
            options.Lockout.MaxFailedAccessAttempts = MaxFailedAttempts;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(LockoutMinutes);
            return Options.Create(options);
        }

        /// <summary>
        /// 建立使用資料庫的 UserManager
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>UserManager</returns>
        private static UserManager<InvolverUser> CreateUserManager(ApplicationDbContext context)
        {
            return new UserManager<InvolverUser>(
                new UserStore<InvolverUser>(context),
                CreateOptions(),
                new PasswordHasher<InvolverUser>(),
                [],
                [],
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                NullLogger<UserManager<InvolverUser>>.Instance);
        }
    }
}
