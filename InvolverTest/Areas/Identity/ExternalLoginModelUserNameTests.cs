using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;

using Involver.Areas.Identity.Pages.Account;
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 用外部登入建立帳號時的用戶名
    /// </summary>
    [TestFixture]
    public class ExternalLoginModelUserNameTests
    {
        private const string Provider = "Google";
        private const string ReturnUrl = "/Novels/Details/1";

        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [TestCase("deleted-abc@example.test")]
        [TestCase("Deleted-abc@example.test")]
        [TestCase("'deleted-abc@example.test")]
        public async Task OnPostConfirmationAsync_WithReservedUserName_ReturnsErrorAndCreatesNoAccount(string email)
        {
            _browser.ReturnFromExternalLogin(Provider, "google-key");

            var errorCount = await _browser.SendAsync(async r =>
            {
                var page = CreatePage(r);
                page.Input = new ExternalLoginModel.InputModel { Email = email };
                await page.OnPostConfirmationAsync(ReturnUrl, CancellationToken.None);
                return page.ModelState["Input.Email"]?.Errors.Count;
            });

            Assert.That(errorCount, Is.EqualTo(1));
            await using var context = _database.CreateContext();
            Assert.That(await context.Users.AnyAsync(), Is.False);
        }

        [Test]
        public async Task OnPostConfirmationAsync_WithLongEmailName_ShortensUserName()
        {
            var userName = await RegisterAsync($"{new string('a', 64)}@example.test");

            Assert.That(userName, Is.EqualTo(new string('a', Parameters.UserNameLength)));
        }

        [Test]
        public async Task OnPostConfirmationAsync_WhenUserNameIsTaken_AddsNumber()
        {
            await RegisterAsync("amy@example.test");

            var userName = await RegisterAsync("AMY@other.test");

            Assert.That(userName, Does.Match("^AMY[0-9]{4,}$"));
        }

        /// <summary>
        /// 加上數字後不能變成系統保留的開頭，否則會員無法註冊
        /// </summary>
        [Test]
        public async Task OnPostConfirmationAsync_WhenNameBeforeReservedPrefixIsTaken_CreatesAccount()
        {
            await RegisterAsync("deleted@example.test");

            var userName = await RegisterAsync("deleted@other.test");

            Assert.That(userName, Does.Match("^deleted[0-9]{4,}$"));
        }

        [Test]
        public async Task OnPostConfirmationAsync_WhenLongUserNameIsTaken_StaysWithinLimit()
        {
            var name = new string('a', 64);
            await RegisterAsync($"{name}@example.test");

            var userName = await RegisterAsync($"{name}@other.test");

            Assert.That(userName, Does.Match("^a+[0-9]{4,}$"));
            Assert.That(userName, Has.Length.EqualTo(Parameters.UserNameLength));
        }

        [TestCase("o'brien@example.test", "obrien")]
        [TestCase("amy+tag@example.test", "amy+tag")]
        [TestCase("'!#@example.test", "user")]
        public async Task OnPostConfirmationAsync_WithSpecialCharacters_KeepsOnlyAllowedCharacters(string email, string expected)
        {
            Assert.That(await RegisterAsync(email), Is.EqualTo(expected));
        }

        /// <summary>
        /// 用外部登入註冊
        /// </summary>
        /// <param name="email">填寫的 Email</param>
        /// <returns>建立的帳號的用戶名；沒有建立時為 null</returns>
        private async Task<string?> RegisterAsync(string email)
        {
            _browser.ReturnFromExternalLogin(Provider, $"key-{email}");
            await _browser.SendAsync(r =>
            {
                var page = CreatePage(r);
                page.Input = new ExternalLoginModel.InputModel { Email = email };
                return page.OnPostConfirmationAsync(ReturnUrl, CancellationToken.None);
            });

            await using var context = _database.CreateContext();
            return await context.Users.Where(u => u.Email == email).Select(u => u.UserName).SingleOrDefaultAsync();
        }

        /// <summary>
        /// 建立外部登入頁
        /// </summary>
        /// <param name="request">請求</param>
        /// <returns>頁面</returns>
        private static ExternalLoginModel CreatePage(IdentityTestRequest request) => request.Attach(new ExternalLoginModel(
            request.SignInManager,
            request.UserManager,
            NullLogger<ExternalLoginModel>.Instance,
            Substitute.For<IAccountEmailService>(),
            Substitute.For<IProfileSetupService>(),
            new UserAccountService(request.Context, request.UserManager),
            new ConfigurationBuilder().AddInMemoryCollection([new(RegistrationSettings.EnabledKey, "true")]).Build()));
    }
}
