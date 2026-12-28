using System.Threading;
using System.Threading.Tasks;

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
            new ConfigurationBuilder().AddInMemoryCollection([new(RegistrationSettings.EnabledKey, "true")]).Build()));
    }
}
