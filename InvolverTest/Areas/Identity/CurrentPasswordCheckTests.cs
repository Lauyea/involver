using System;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity;
using Involver.Areas.Identity.Pages.Account.Manage;
using Involver.Services;
using Involver.Services.Email;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 帳號管理頁面檢查目前的密碼：和登入頁共用失敗次數與鎖定
    /// </summary>
    [TestFixture]
    public class CurrentPasswordCheckTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string Provider = "Google";
        private const string ProviderKey = "google-key";
        private const int MaxFailedAttempts = 3;
        private const int LockoutMinutes = 7;

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;
        private IUserAccountService _userAccounts = null!;
        private IAccountEmailService _accountEmails = null!;

        /// <summary>
        /// 需要輸入目前密碼的頁面
        /// </summary>
        public enum PasswordPage
        {
            /// <summary>變更密碼</summary>
            ChangePassword,

            /// <summary>刪除帳號</summary>
            DeletePersonalData,

            /// <summary>重設驗證器</summary>
            ResetAuthenticator,

            /// <summary>查看驗證器的金鑰</summary>
            EnableAuthenticator,

            /// <summary>變更 Email</summary>
            Email,

            /// <summary>關閉兩步驟驗證</summary>
            Disable2fa,

            /// <summary>重新產生復原碼</summary>
            GenerateRecoveryCodes,

            /// <summary>連結外部登入</summary>
            LinkLogin,

            /// <summary>移除外部登入</summary>
            RemoveLogin,
        }

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _userAccounts = Substitute.For<IUserAccountService>();
            _accountEmails = Substitute.For<IAccountEmailService>();
            // 數字和 Program.cs 不同，才看得出說明是從設定讀的
            _browser = new IdentityTestBrowser(_database, options =>
            {
                options.Lockout.MaxFailedAccessAttempts = MaxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(LockoutMinutes);
            });
            await _browser.SendAsync(async r =>
            {
                var user = new InvolverUser { Id = UserId, UserName = "member", Email = "member@example.test", TwoFactorEnabled = true };
                await r.UserManager.CreateAsync(user, _password);
                return await r.UserManager.AddLoginAsync(user, new UserLoginInfo(Provider, ProviderKey, Provider));
            });
            await _browser.SignInAsync(UserId);
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task OnPostAsync_WithWrongPassword_CountsFailureAndExplainsRule([Values] PasswordPage page)
        {
            var (result, message) = await SubmitAsync(page, "wrong");

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(message, Does.Contain($"{MaxFailedAttempts} 次").And.Contain($"{LockoutMinutes} 分鐘"));
            Assert.That((await GetUserAsync()).AccessFailedCount, Is.EqualTo(1));
            Assert.That(_browser.IsSignedIn, Is.True);
        }

        [Test]
        public async Task OnPostAsync_WhenFailuresReachLimit_LocksAccountAndSignsOut([Values] PasswordPage page)
        {
            IActionResult result = null!;
            for (var i = 0; i < MaxFailedAttempts; i++)
            {
                Assert.That(_browser.IsSignedIn, Is.True);
                (result, _) = await SubmitAsync(page, "wrong");
            }

            Assert.That((await GetUserAsync()).LockoutEnd, Is.GreaterThan(DateTimeOffset.UtcNow));
            var redirect = (RedirectToPageResult)result;
            Assert.That(redirect.PageName, Is.EqualTo("/Account/Login"));
            Assert.That(redirect.RouteValues!["notice"], Is.EqualTo(LoginNotice.LockedOut));
            Assert.That(_browser.IsSignedIn, Is.False);
        }

        [Test]
        public async Task OnPostAsync_WhenLockedOut_RejectsCorrectPasswordAndSignsOut([Values] PasswordPage page)
        {
            await _browser.SendAsync(async r => await r.UserManager.SetLockoutEndDateAsync(await r.FindUserAsync(UserId), DateTimeOffset.UtcNow.AddMinutes(1)));
            var passwordHash = (await GetUserAsync()).PasswordHash;

            var (result, _) = await SubmitAsync(page, _password);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            Assert.That(_browser.IsSignedIn, Is.False);
            Assert.That((await GetUserAsync()).PasswordHash, Is.EqualTo(passwordHash));
            Assert.That(await GetAuthenticatorKeyAsync(), Is.Null);
            Assert.That((await GetUserAsync()).TwoFactorEnabled, Is.True);
            Assert.That(await CountRecoveryCodesAsync(), Is.Zero);
            Assert.That(await CountLoginsAsync(), Is.EqualTo(1));
            await _userAccounts.DidNotReceive().AnonymizeAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>());
            await _accountEmails.DidNotReceive().SendEmailChangeConfirmationAsync(Arg.Any<InvolverUser>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_ResetsFailureCount([Values] PasswordPage page)
        {
            await SubmitAsync(page, "wrong");

            await SubmitAsync(page, _password);

            Assert.That((await GetUserAsync()).AccessFailedCount, Is.Zero);
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_ChangesPasswordAndStaysSignedIn()
        {
            await SubmitAsync(PasswordPage.ChangePassword, _password);

            Assert.That(await _browser.SendAsync(async r => await r.UserManager.CheckPasswordAsync(await r.FindUserAsync(UserId), NewPassword)), Is.True);
            Assert.That(_browser.SecurityStamp, Is.EqualTo((await GetUserAsync()).SecurityStamp));
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_DeletesAccount()
        {
            await SubmitAsync(PasswordPage.DeletePersonalData, _password);

            await _userAccounts.Received(1).AnonymizeAsync(Arg.Is<InvolverUser>(u => u.Id == UserId), Arg.Any<CancellationToken>());
            Assert.That(_browser.IsSignedIn, Is.False);
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_ResetsAuthenticator()
        {
            await SubmitAsync(PasswordPage.ResetAuthenticator, _password);

            Assert.That(await GetAuthenticatorKeyAsync(), Is.Not.Null);
            Assert.That(_browser.SecurityStamp, Is.EqualTo((await GetUserAsync()).SecurityStamp));
        }

        [Test]
        public async Task OnPostChangeEmailAsync_WithCorrectPassword_SendsConfirmation()
        {
            await SubmitAsync(PasswordPage.Email, _password);

            await _accountEmails.Received(1).SendEmailChangeConfirmationAsync(Arg.Is<InvolverUser>(u => u.Id == UserId), NewEmail, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_DisablesTwoFactor()
        {
            await SubmitAsync(PasswordPage.Disable2fa, _password);

            Assert.That((await GetUserAsync()).TwoFactorEnabled, Is.False);
        }

        [Test]
        public async Task OnPostAsync_WithCorrectPassword_GeneratesRecoveryCodes()
        {
            await SubmitAsync(PasswordPage.GenerateRecoveryCodes, _password);

            Assert.That(await CountRecoveryCodesAsync(), Is.EqualTo(10));
        }

        [Test]
        public async Task OnPostLinkLoginAsync_OnlyWithCorrectPassword_RedirectsToProvider()
        {
            var (wrongPasswordResult, _) = await SubmitAsync(PasswordPage.LinkLogin, "wrong");
            var (result, _) = await SubmitAsync(PasswordPage.LinkLogin, _password);

            Assert.That(wrongPasswordResult, Is.Not.InstanceOf<ChallengeResult>());
            Assert.That(((ChallengeResult)result).AuthenticationSchemes, Is.EqualTo(new[] { Provider }));
        }

        [Test]
        public async Task OnPostRemoveLoginAsync_OnlyWithCorrectPassword_RemovesLogin()
        {
            await SubmitAsync(PasswordPage.RemoveLogin, "wrong");
            Assert.That(await CountLoginsAsync(), Is.EqualTo(1));

            await SubmitAsync(PasswordPage.RemoveLogin, _password);

            Assert.That(await CountLoginsAsync(), Is.Zero);
            Assert.That(_browser.SecurityStamp, Is.EqualTo((await GetUserAsync()).SecurityStamp));
        }

        /// <summary>
        /// 外部登入回來時，沒有經過連結的步驟（沒有帶上帳號 ID）就不能連結
        /// </summary>
        [Test]
        public async Task OnGetLinkLoginCallbackAsync_WithoutLinkStep_DoesNotAddLogin()
        {
            _browser.ReturnFromExternalLogin("Facebook", "facebook-key");

            Assert.That(async () => await _browser.SendAsync(r => CreateExternalLogins(r).OnGetLinkLoginCallbackAsync()), Throws.InvalidOperationException);

            Assert.That(await CountLoginsAsync(), Is.EqualTo(1));
        }

        /// <summary>
        /// 變更後的 Email
        /// </summary>
        private const string NewEmail = "new@example.test";

        /// <summary>
        /// 變更後的密碼
        /// </summary>
        private string NewPassword => $"{_password}2";

        /// <summary>
        /// 送出表單
        /// </summary>
        /// <param name="page">頁面</param>
        /// <param name="password">目前的密碼</param>
        /// <returns>頁面的回應，以及顯示的錯誤訊息</returns>
        private Task<(IActionResult Result, string? Message)> SubmitAsync(PasswordPage page, string password) => _browser.SendAsync(async r =>
        {
            PageModel model;
            IActionResult result;
            if (page == PasswordPage.ChangePassword)
            {
                var changePassword = r.Attach(new ChangePasswordModel(r.UserManager, r.SignInManager, NullLogger<ChangePasswordModel>.Instance));
                changePassword.Input = new ChangePasswordModel.InputModel { OldPassword = password, NewPassword = NewPassword, ConfirmPassword = NewPassword };
                model = changePassword;
                result = await changePassword.OnPostAsync();
            }
            else if (page == PasswordPage.ResetAuthenticator)
            {
                var resetAuthenticator = r.Attach(new ResetAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<ResetAuthenticatorModel>.Instance));
                resetAuthenticator.Input = new ResetAuthenticatorModel.InputModel { Password = password };
                model = resetAuthenticator;
                result = await resetAuthenticator.OnPostAsync();
            }
            else if (page == PasswordPage.EnableAuthenticator)
            {
                var enableAuthenticator = r.Attach(new EnableAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<EnableAuthenticatorModel>.Instance, UrlEncoder.Default));
                enableAuthenticator.Input = new EnableAuthenticatorModel.InputModel { Password = password };
                model = enableAuthenticator;
                result = await enableAuthenticator.OnPostShowKeyAsync();
            }
            else if (page == PasswordPage.Email)
            {
                var email = r.Attach(new EmailModel(r.UserManager, r.SignInManager, _accountEmails, NullLogger<EmailModel>.Instance));
                email.Input = new EmailModel.InputModel { NewEmail = NewEmail, Password = password };
                model = email;
                result = await email.OnPostChangeEmailAsync();
            }
            else if (page == PasswordPage.Disable2fa)
            {
                var disable2fa = r.Attach(new Disable2faModel(r.UserManager, r.SignInManager, NullLogger<Disable2faModel>.Instance));
                disable2fa.Input = new Disable2faModel.InputModel { Password = password };
                model = disable2fa;
                result = await disable2fa.OnPostAsync();
            }
            else if (page == PasswordPage.GenerateRecoveryCodes)
            {
                var recoveryCodes = r.Attach(new GenerateRecoveryCodesModel(r.UserManager, r.SignInManager, NullLogger<GenerateRecoveryCodesModel>.Instance));
                recoveryCodes.Input = new GenerateRecoveryCodesModel.InputModel { Password = password };
                model = recoveryCodes;
                result = await recoveryCodes.OnPostAsync();
            }
            else if (page is PasswordPage.LinkLogin or PasswordPage.RemoveLogin)
            {
                var externalLogins = CreateExternalLogins(r);
                externalLogins.Input = new ExternalLoginsModel.InputModel { Password = password };
                model = externalLogins;
                result = page == PasswordPage.LinkLogin
                    ? await externalLogins.OnPostLinkLoginAsync(Provider)
                    : await externalLogins.OnPostRemoveLoginAsync(Provider, ProviderKey);
            }
            else
            {
                var deleteAccount = r.Attach(new DeletePersonalDataModel(r.UserManager, r.SignInManager, NullLogger<DeletePersonalDataModel>.Instance, _userAccounts));
                deleteAccount.Input = new DeletePersonalDataModel.InputModel { Password = password };
                model = deleteAccount;
                result = await deleteAccount.OnPostAsync(CancellationToken.None);
            }

            var message = model.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).SingleOrDefault();
            return (result, message);
        });

        /// <summary>
        /// 建立外部登入的管理頁
        /// </summary>
        /// <param name="request">請求</param>
        /// <returns>頁面</returns>
        private static ExternalLoginsModel CreateExternalLogins(IdentityTestRequest request)
        {
            var page = request.Attach(new ExternalLoginsModel(request.UserManager, request.SignInManager, NullLogger<ExternalLoginsModel>.Instance));
            // 產生回來的網址時要知道目前是哪一頁
            var routeData = new RouteData { Values = { ["page"] = "/Account/Manage/ExternalLogins" } };
            page.Url.ActionContext.Returns(new ActionContext(request.HttpContext, routeData, new ActionDescriptor()));
            return page;
        }

        /// <summary>
        /// 帳號連結的外部登入數量
        /// </summary>
        /// <returns>數量</returns>
        private Task<int> CountLoginsAsync() => _browser.SendAsync(async r => (await r.UserManager.GetLoginsAsync(await r.FindUserAsync(UserId))).Count);

        /// <summary>
        /// 帳號的復原碼數量
        /// </summary>
        /// <returns>數量</returns>
        private Task<int> CountRecoveryCodesAsync() => _browser.SendAsync(async r => await r.UserManager.CountRecoveryCodesAsync(await r.FindUserAsync(UserId)));

        /// <summary>
        /// 讀出資料庫裡的帳號
        /// </summary>
        /// <returns>帳號</returns>
        private Task<InvolverUser> GetUserAsync() => _browser.SendAsync(r => r.FindUserAsync(UserId));

        /// <summary>
        /// 讀出驗證器的金鑰
        /// </summary>
        /// <returns>金鑰；還沒有產生時為 null</returns>
        private Task<string?> GetAuthenticatorKeyAsync() => _browser.SendAsync(async r => await r.UserManager.GetAuthenticatorKeyAsync(await r.FindUserAsync(UserId)));
    }
}
