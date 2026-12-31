using System;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity.Pages.Account.Manage;
using Involver.Services.Email;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 只用外部登入、沒有密碼的帳號：透過信箱設定密碼
    /// </summary>
    [TestFixture]
    public class AccountWithoutPasswordTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string OtherUserId = "7a1f0c52-4a52-4b77-9d52-0b6b7c0c6a10";

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;
        private IAccountEmailService _accountEmails = null!;

        /// <summary>
        /// 需要先有密碼的頁面
        /// </summary>
        public enum ProtectedPage
        {
            /// <summary>打開設定驗證器</summary>
            EnableAuthenticator,

            /// <summary>在設定驗證器送出密碼</summary>
            EnableAuthenticatorShowKey,

            /// <summary>打開重設驗證器</summary>
            ResetAuthenticator,

            /// <summary>送出重設驗證器</summary>
            ResetAuthenticatorPost,

            /// <summary>送出變更 Email</summary>
            Email,

            /// <summary>打開關閉兩步驟驗證</summary>
            Disable2fa,

            /// <summary>送出關閉兩步驟驗證</summary>
            Disable2faPost,

            /// <summary>打開重新產生復原碼</summary>
            GenerateRecoveryCodes,

            /// <summary>送出重新產生復原碼</summary>
            GenerateRecoveryCodesPost,

            /// <summary>送出連結外部登入</summary>
            LinkLogin,

            /// <summary>送出移除外部登入</summary>
            RemoveLogin,
        }

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
            _accountEmails = Substitute.For<IAccountEmailService>();
            foreach (var (id, name) in new[] { (UserId, "member"), (OtherUserId, "other") })
            {
                await _browser.SendAsync(async r =>
                {
                    var user = new InvolverUser { Id = id, UserName = name, Email = $"{name}@example.test", EmailConfirmed = true, TwoFactorEnabled = true };
                    await r.UserManager.CreateAsync(user);
                    await r.UserManager.AddLoginAsync(user, new UserLoginInfo("Google", $"google-{name}", "Google"));
                    return await r.UserManager.AddLoginAsync(user, new UserLoginInfo("Facebook", $"facebook-{name}", "Facebook"));
                });
            }
            await _browser.SignInAsync(UserId);
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task ProtectedPage_WithoutPassword_RedirectsToSetPassword([Values] ProtectedPage page)
        {
            var stamp = (await GetUserAsync()).SecurityStamp;

            var result = await _browser.SendAsync(r =>
            {
                var enableAuthenticator = r.Attach(new EnableAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<EnableAuthenticatorModel>.Instance, UrlEncoder.Default));
                var resetAuthenticator = r.Attach(new ResetAuthenticatorModel(r.UserManager, r.SignInManager, NullLogger<ResetAuthenticatorModel>.Instance));
                var email = r.Attach(new EmailModel(r.UserManager, r.SignInManager, _accountEmails, NullLogger<EmailModel>.Instance));
                email.Input = new EmailModel.InputModel { NewEmail = "new@example.test" };
                var disable2fa = r.Attach(new Disable2faModel(r.UserManager, r.SignInManager, NullLogger<Disable2faModel>.Instance));
                var recoveryCodes = r.Attach(new GenerateRecoveryCodesModel(r.UserManager, r.SignInManager, NullLogger<GenerateRecoveryCodesModel>.Instance));
                var externalLogins = r.Attach(new ExternalLoginsModel(r.UserManager, r.SignInManager, NullLogger<ExternalLoginsModel>.Instance));
                return page switch
                {
                    ProtectedPage.EnableAuthenticator => enableAuthenticator.OnGetAsync(),
                    ProtectedPage.EnableAuthenticatorShowKey => enableAuthenticator.OnPostShowKeyAsync(),
                    ProtectedPage.ResetAuthenticator => resetAuthenticator.OnGetAsync(),
                    ProtectedPage.ResetAuthenticatorPost => resetAuthenticator.OnPostAsync(),
                    ProtectedPage.Disable2fa => disable2fa.OnGetAsync(),
                    ProtectedPage.Disable2faPost => disable2fa.OnPostAsync(),
                    ProtectedPage.GenerateRecoveryCodes => recoveryCodes.OnGetAsync(),
                    ProtectedPage.GenerateRecoveryCodesPost => recoveryCodes.OnPostAsync(),
                    ProtectedPage.LinkLogin => externalLogins.OnPostLinkLoginAsync("Google"),
                    ProtectedPage.RemoveLogin => externalLogins.OnPostRemoveLoginAsync("Google", "google-member"),
                    _ => email.OnPostChangeEmailAsync(),
                };
            });

            Assert.That(((RedirectToPageResult)result).PageName, Is.EqualTo("./SetPassword"));
            Assert.That((await GetUserAsync()).SecurityStamp, Is.EqualTo(stamp));
            Assert.That(_accountEmails.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task SetPasswordSendLink_WithOnlyFieldErrors_SendsEmail()
        {
            _accountEmails.SendPasswordSetupAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>()).Returns(true);

            // 寄信的按鈕不送出密碼欄位，必填的錯誤不能擋下寄信
            var isSent = await SendLinkAsync("NewPassword");

            Assert.That(isSent, Is.True);
            await _accountEmails.Received(1).SendPasswordSetupAsync(Arg.Is<InvolverUser>(u => u.Id == UserId), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task SetPasswordSendLink_WhenRecaptchaFails_DoesNotSendEmail()
        {
            var isSent = await SendLinkAsync(string.Empty);

            Assert.That(isSent, Is.False);
            Assert.That(_accountEmails.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task SetPasswordSendLink_WhenAccountHasPassword_DoesNotSendEmail()
        {
            await _browser.SendAsync(async r => await r.UserManager.AddPasswordAsync(await r.FindUserAsync(UserId), _password));

            await SendLinkAsync("NewPassword");

            Assert.That(_accountEmails.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task SetPassword_WithLinkFromEmail_SetsPasswordAndKeepsExternalLogins()
        {
            var isLinkValid = await SetPasswordAsync(await CreateSetupCodeAsync(UserId));

            Assert.That(isLinkValid, Is.True);
            Assert.That(await IsPasswordCorrectAsync(), Is.True);
            Assert.That(await CountLoginsAsync(), Is.EqualTo(2));
            Assert.That(_browser.SecurityStamp, Is.EqualTo((await GetUserAsync()).SecurityStamp));
        }

        [Test]
        public async Task SetPassword_WithoutValidLink_DoesNotSetPassword()
        {
            var resetCode = await _browser.SendAsync(async r => Encode(await r.UserManager.GeneratePasswordResetTokenAsync(await r.FindUserAsync(UserId))));

            foreach (var code in new[] { null, "", "not-base64!", resetCode, await CreateSetupCodeAsync(OtherUserId) })
            {
                Assert.That(await SetPasswordAsync(code), Is.False);
            }

            Assert.That((await GetUserAsync()).PasswordHash, Is.Null);
        }

        /// <summary>
        /// 按下寄設定密碼信的按鈕
        /// </summary>
        /// <param name="errorKey">送出前 ModelState 已經有的錯誤；人機驗證的錯誤是空字串</param>
        /// <returns>頁面是否顯示已經寄出</returns>
        private Task<bool> SendLinkAsync(string errorKey) => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new SetPasswordModel(r.UserManager, r.SignInManager, _accountEmails));
            page.ModelState.AddModelError(errorKey, "錯誤");
            await page.OnPostSendLinkAsync();
            return page.IsLinkSent;
        });

        /// <summary>
        /// 送出設定密碼的表單
        /// </summary>
        /// <param name="code">信裡的驗證碼</param>
        /// <returns>連結是否有效</returns>
        private Task<bool> SetPasswordAsync(string? code) => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new SetPasswordModel(r.UserManager, r.SignInManager, _accountEmails));
            page.Input = new SetPasswordModel.InputModel { NewPassword = _password, ConfirmPassword = _password, Code = code };
            await page.OnPostAsync();
            return page.IsLinkValid;
        });

        /// <summary>
        /// 產生設定密碼信裡的驗證碼
        /// </summary>
        /// <param name="userId">帳號 ID</param>
        /// <returns>驗證碼</returns>
        private Task<string> CreateSetupCodeAsync(string userId) => _browser.SendAsync(async r =>
            Encode(await r.UserManager.GenerateUserTokenAsync(await r.FindUserAsync(userId), TokenOptions.DefaultProvider, AccountEmailService.PasswordSetupPurpose)));

        /// <summary>
        /// 轉成網址裡的格式
        /// </summary>
        /// <param name="token">Identity 產生的驗證碼</param>
        /// <returns>Base64Url 編碼的驗證碼</returns>
        private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

        /// <summary>
        /// 新密碼是否已經生效
        /// </summary>
        /// <returns>可以用新密碼登入時為 true</returns>
        private Task<bool> IsPasswordCorrectAsync() => _browser.SendAsync(async r => await r.UserManager.CheckPasswordAsync(await r.FindUserAsync(UserId), _password));

        /// <summary>
        /// 帳號連結的外部登入數量
        /// </summary>
        /// <param name="userId">帳號 ID</param>
        /// <returns>數量</returns>
        private Task<int> CountLoginsAsync(string userId = UserId) => _browser.SendAsync(async r => (await r.UserManager.GetLoginsAsync(await r.FindUserAsync(userId))).Count);

        /// <summary>
        /// 讀出資料庫裡的帳號
        /// </summary>
        /// <returns>帳號</returns>
        private Task<InvolverUser> GetUserAsync() => _browser.SendAsync(r => r.FindUserAsync(UserId));
    }
}
