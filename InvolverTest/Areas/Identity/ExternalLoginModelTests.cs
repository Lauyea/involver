using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity.Pages.Account;
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 外部登入時的兩步驟驗證
    /// </summary>
    [TestFixture]
    public class ExternalLoginModelTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string Provider = "Google";
        private const string ProviderKey = "google-key";
        private const string ReturnUrl = "/Novels/Details/1";

        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
            await _browser.SendAsync(async r =>
            {
                var user = new InvolverUser { Id = UserId, UserName = "member", Email = "member@example.test", EmailConfirmed = true };
                await r.UserManager.CreateAsync(user);
                return await r.UserManager.AddLoginAsync(user, new UserLoginInfo(Provider, ProviderKey, Provider));
            });
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task OnGetCallbackAsync_WithoutTwoFactor_SignsInDirectly()
        {
            var result = await CallbackAsync();

            Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo(ReturnUrl));
            Assert.That(_browser.IsSignedIn, Is.True);
        }

        [Test]
        public async Task OnGetCallbackAsync_WithTwoFactor_RedirectsToTwoFactorPageBeforeSigningIn()
        {
            await EnableTwoFactorAsync();

            var result = await CallbackAsync();

            var redirect = (RedirectToPageResult)result;
            Assert.That(redirect.PageName, Is.EqualTo("./LoginWith2fa"));
            Assert.That(redirect.RouteValues!["ReturnUrl"], Is.EqualTo(ReturnUrl));
            Assert.That(_browser.IsSignedIn, Is.False);
        }

        [Test]
        public async Task OnGetCallbackAsync_WithTwoFactor_SignsInAfterRecoveryCode()
        {
            var recoveryCode = await EnableTwoFactorAsync();
            await CallbackAsync();

            var result = await _browser.SendAsync(r =>
            {
                var page = r.Attach(new LoginWithRecoveryCodeModel(r.SignInManager, NullLogger<LoginWithRecoveryCodeModel>.Instance));
                page.Input = new LoginWithRecoveryCodeModel.InputModel { RecoveryCode = recoveryCode };
                return page.OnPostAsync(ReturnUrl);
            });

            Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo(ReturnUrl));
            Assert.That(_browser.IsSignedIn, Is.True);
        }

        /// <summary>
        /// 從外部登入的網站回來
        /// </summary>
        /// <returns>頁面的回應</returns>
        private Task<IActionResult> CallbackAsync()
        {
            _browser.ReturnFromExternalLogin(Provider, ProviderKey);
            return _browser.SendAsync(r => CreatePage(r).OnGetCallbackAsync(ReturnUrl));
        }

        /// <summary>
        /// 開啟兩步驟驗證
        /// </summary>
        /// <returns>一組復原碼</returns>
        private Task<string> EnableTwoFactorAsync() => _browser.SendAsync(async r =>
        {
            var user = await r.FindUserAsync(UserId);
            await r.UserManager.ResetAuthenticatorKeyAsync(user);
            await r.UserManager.SetTwoFactorEnabledAsync(user, true);
            return (await r.UserManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 1))!.Single();
        });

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
