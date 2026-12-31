using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity;
using Involver.Areas.Identity.Pages.Account;
using Involver.Areas.Identity.Pages.Account.Manage;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 帳號管理頁面執行前確認登入狀態仍然有效，以及變更帳號後目前的瀏覽器維持登入
    /// </summary>
    [TestFixture]
    public class CurrentSignInPageFilterTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string PagePath = "/Identity/Account/Manage";

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;
        private IdentityTestBrowser _otherBrowser = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
            _otherBrowser = new IdentityTestBrowser(_database);
            await _browser.SendAsync(r => r.UserManager.CreateAsync(new InvolverUser { Id = UserId, UserName = "member", Email = "member@example.test" }, _password));
            await _browser.SignInAsync(UserId);
            await _otherBrowser.SignInAsync(UserId);
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _otherBrowser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenSignInIsCurrent_RunsPage()
        {
            var (executed, result) = await RunFilterAsync(_browser);

            Assert.That(executed, Is.True);
            Assert.That(result, Is.Null);
            Assert.That(_browser.IsSignedIn, Is.True);
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_AfterPasswordChangedInOtherBrowser_SignsOutAndRedirectsToLogin()
        {
            await _otherBrowser.SendAsync(async r => await r.UserManager.ChangePasswordAsync(await r.FindUserAsync(UserId), _password, $"{_password}2"));

            var (executed, result) = await RunFilterAsync(_browser);

            Assert.That(executed, Is.False);
            Assert.That(_browser.IsSignedIn, Is.False);
            var redirect = (RedirectToPageResult)result!;
            Assert.That(redirect.PageName, Is.EqualTo("/Account/Login"));
            Assert.That(redirect.RouteValues!["returnUrl"], Is.EqualTo(PagePath));
            Assert.That(redirect.RouteValues["notice"], Is.EqualTo(LoginNotice.SignInExpired));
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenAccountNoLongerExists_SignsOut()
        {
            await _otherBrowser.SendAsync(async r => await r.UserManager.DeleteAsync(await r.FindUserAsync(UserId)));

            var (executed, _) = await RunFilterAsync(_browser);

            Assert.That(executed, Is.False);
            Assert.That(_browser.IsSignedIn, Is.False);
        }

        [Test]
        public async Task EnableAuthenticator_WhenKeyIsCreated_KeepsCurrentBrowserSignedIn()
        {
            await ShowAuthenticatorKeyAsync();

            await AssertOnlyCurrentBrowserIsSignedInAsync();
        }

        [Test]
        public async Task EnableAuthenticator_WhenTwoFactorIsEnabled_KeepsCurrentBrowserSignedIn()
        {
            var confirmationToken = await ShowAuthenticatorKeyAsync();
            await _browser.SendAsync(async r =>
            {
                // 驗證碼由手機的 App 產生，這裡換成一定通過的檢查
                r.UserManager.RegisterTokenProvider(r.UserManager.Options.Tokens.AuthenticatorTokenProvider, new AcceptAllTokenProvider());
                var page = r.Attach(new EnableAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<EnableAuthenticatorModel>.Instance, UrlEncoder.Default));
                page.Input = new EnableAuthenticatorModel.InputModel { Code = "123456", ConfirmationToken = confirmationToken };
                return await page.OnPostAsync();
            });

            Assert.That(await _browser.SendAsync(async r => (await r.FindUserAsync(UserId)).TwoFactorEnabled), Is.True);
            await AssertOnlyCurrentBrowserIsSignedInAsync();
        }

        [Test]
        public async Task Disable2fa_WhenDisabled_KeepsCurrentBrowserSignedIn()
        {
            await _browser.SendAsync(r =>
            {
                var page = r.Attach(new Disable2faModel(r.UserManager, r.SignInManager, NullLogger<Disable2faModel>.Instance));
                page.Input = new Disable2faModel.InputModel { Password = _password };
                return page.OnPostAsync();
            });

            await AssertOnlyCurrentBrowserIsSignedInAsync();
        }

        [Test]
        public async Task ConfirmEmailChange_WhenSignInIsCurrent_RenewsSignIn()
        {
            await ConfirmEmailChangeAsync(_browser);

            await AssertOnlyCurrentBrowserIsSignedInAsync();
        }

        [Test]
        public async Task ConfirmEmailChange_WhenSignInIsNoLongerCurrent_ChangesEmailWithoutRenewingSignIn()
        {
            await _otherBrowser.SendAsync(async r => await r.UserManager.UpdateSecurityStampAsync(await r.FindUserAsync(UserId)));
            var stampBefore = _browser.SecurityStamp;

            await ConfirmEmailChangeAsync(_browser);

            Assert.That(await _browser.SendAsync(async r => (await r.FindUserAsync(UserId)).Email), Is.EqualTo("new@example.test"));
            Assert.That(_browser.SecurityStamp, Is.EqualTo(stampBefore));
            Assert.That((await RunFilterAsync(_browser)).Executed, Is.False);
        }

        [Test]
        public async Task ConfirmEmailChange_WhenNotSignedIn_ChangesEmailWithoutSigningIn()
        {
            using var anonymous = new IdentityTestBrowser(_database);

            await ConfirmEmailChangeAsync(anonymous);

            Assert.That(await _browser.SendAsync(async r => (await r.FindUserAsync(UserId)).Email), Is.EqualTo("new@example.test"));
            Assert.That(anonymous.IsSignedIn, Is.False);
        }

        /// <summary>
        /// 在設定驗證器的頁面輸入密碼，顯示金鑰
        /// </summary>
        /// <returns>已經輸入過密碼的證明</returns>
        private Task<string> ShowAuthenticatorKeyAsync() => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new EnableAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<EnableAuthenticatorModel>.Instance, UrlEncoder.Default));
            page.Input = new EnableAuthenticatorModel.InputModel { Password = _password };
            await page.OnPostShowKeyAsync();
            return page.Input.ConfirmationToken;
        });

        /// <summary>
        /// 開啟變更 Email 的確認連結
        /// </summary>
        /// <param name="browser">開連結的瀏覽器</param>
        /// <returns>完成的工作</returns>
        private static Task ConfirmEmailChangeAsync(IdentityTestBrowser browser) => browser.SendAsync(async r =>
        {
            var token = await r.UserManager.GenerateChangeEmailTokenAsync(await r.FindUserAsync(UserId), "new@example.test");
            var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            return await r.Attach(new ConfirmEmailChangeModel(r.UserManager, r.SignInManager)).OnGetAsync(UserId, "new@example.test", code);
        });

        /// <summary>
        /// 變更帳號之後，做變更的瀏覽器還可以使用帳號管理，另一個瀏覽器要重新登入
        /// </summary>
        /// <returns>完成的工作</returns>
        private async Task AssertOnlyCurrentBrowserIsSignedInAsync()
        {
            Assert.That((await RunFilterAsync(_browser)).Executed, Is.True);
            Assert.That((await RunFilterAsync(_otherBrowser)).Executed, Is.False);
        }

        /// <summary>
        /// 執行一次檢查
        /// </summary>
        /// <param name="browser">送出請求的瀏覽器</param>
        /// <returns>頁面有沒有執行，以及檢查的回應</returns>
        private static Task<(bool Executed, IActionResult? Result)> RunFilterAsync(IdentityTestBrowser browser) => browser.SendAsync(async r =>
        {
            r.HttpContext.Request.Path = PagePath;
            var pageContext = new PageContext { HttpContext = r.HttpContext, RouteData = new(), ActionDescriptor = new() };
            var context = new PageHandlerExecutingContext(pageContext, [], null, new Dictionary<string, object?>(), new object());
            var executed = false;

            await new CurrentSignInPageFilter(r.SignInManager).OnPageHandlerExecutionAsync(context, () =>
            {
                executed = true;
                return Task.FromResult(new PageHandlerExecutedContext(pageContext, [], null, new object()));
            });

            return (executed, context.Result);
        });

        /// <summary>
        /// 任何驗證碼都通過的兩步驟驗證
        /// </summary>
        private sealed class AcceptAllTokenProvider : IUserTwoFactorTokenProvider<InvolverUser>
        {
            /// <inheritdoc />
            public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<InvolverUser> manager, InvolverUser user) => Task.FromResult(true);

            /// <inheritdoc />
            public Task<string> GenerateAsync(string purpose, UserManager<InvolverUser> manager, InvolverUser user) => Task.FromResult("123456");

            /// <inheritdoc />
            public Task<bool> ValidateAsync(string purpose, string token, UserManager<InvolverUser> manager, InvolverUser user) => Task.FromResult(true);
        }
    }
}
