using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity.Pages.Account;
using Involver.Common;
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 註冊、忘記密碼與重設密碼頁的回應，不因為 Email 有沒有帳號而不同
    /// </summary>
    [TestFixture]
    public class RegisteredEmailPrivacyTests
    {
        private const string RegisteredEmail = "member@example.test";
        private const string NewEmail = "new@example.test";
        private const string Provider = "Google";

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;
        private IAccountEmailService _accountEmails = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _accountEmails = Substitute.For<IAccountEmailService>();
            _browser = new IdentityTestBrowser(_database, options =>
            {
                options.SignIn.RequireConfirmedAccount = true;
                options.User.RequireUniqueEmail = true;
            });
            await _browser.SendAsync(r => r.UserManager.CreateAsync(
                new InvolverUser { UserName = "original", Email = RegisteredEmail, EmailConfirmed = true }, _password));
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task Register_WithRegisteredEmail_ShowsSameResultAsNewEmail([Values] bool isEmailSent)
        {
            SetEmailResult(isEmailSent);

            var registered = (RedirectToPageResult)(await RegisterAsync("someone", RegisteredEmail)).Result;
            var created = (RedirectToPageResult)(await RegisterAsync("another", NewEmail)).Result;

            Assert.That(registered.PageName, Is.EqualTo(created.PageName));
            Assert.That(registered.RouteValues, Is.EquivalentTo(created.RouteValues!));
            await _accountEmails.Received(1).SendAlreadyRegisteredAsync(Arg.Is<InvolverUser>(u => u.Email == RegisteredEmail), Arg.Any<CancellationToken>());
            await using var context = _database.CreateContext();
            Assert.That(await context.Users.CountAsync(u => u.Email == RegisteredEmail), Is.EqualTo(1));
        }

        [Test]
        public async Task Register_WithTakenUserNameAndRegisteredEmail_ReportsOnlyUserName()
        {
            var (result, errors) = await RegisterAsync("original", RegisteredEmail);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(errors, Has.Length.EqualTo(1));
            Assert.That(errors[0], Does.Not.Contain(RegisteredEmail));
            await _accountEmails.DidNotReceive().SendAlreadyRegisteredAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task ExternalRegister_WithRegisteredEmail_ShowsSameResultAsNewEmail()
        {
            SetEmailResult(true);

            var registered = (RedirectToPageResult)(await ExternalRegisterAsync(RegisteredEmail)).Result;
            var created = (RedirectToPageResult)(await ExternalRegisterAsync(NewEmail)).Result;

            Assert.That(registered.PageName, Is.EqualTo(created.PageName));
            Assert.That(registered.RouteValues, Is.EquivalentTo(created.RouteValues!));
            await _accountEmails.Received(1).SendAlreadyRegisteredAsync(Arg.Is<InvolverUser>(u => u.Email == RegisteredEmail), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task ExternalRegister_WithRegisteredEmailVerifiedByProvider_ExplainsDirectly()
        {
            var (result, errors) = await ExternalRegisterAsync(RegisteredEmail, verifiedEmail: RegisteredEmail);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(errors.Single(), Does.Contain("已經有帳號"));
            await _accountEmails.DidNotReceive().SendAlreadyRegisteredAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task ForgotPassword_WhenEmailIsNotSent_ShowsSameResultAsUnknownEmail()
        {
            SetEmailResult(false);

            var registered = (RedirectToPageResult)await ForgotPasswordAsync(RegisteredEmail);
            var unknown = (RedirectToPageResult)await ForgotPasswordAsync(NewEmail);

            Assert.That(registered.PageName, Is.EqualTo(unknown.PageName));
            await _accountEmails.Received(1).SendPasswordResetAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task ResetPassword_WithInvalidCode_ShowsSameErrorAsUnknownEmail()
        {
            var registered = await ResetPasswordAsync(RegisteredEmail);
            var unknown = await ResetPasswordAsync(NewEmail);

            Assert.That(registered, Has.Length.EqualTo(1));
            Assert.That(unknown, Is.EqualTo(registered));
        }

        /// <summary>
        /// 設定寄信的結果
        /// </summary>
        /// <param name="isSent">是否寄送成功</param>
        private void SetEmailResult(bool isSent)
        {
            _accountEmails.SendEmailConfirmationAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>()).Returns(isSent);
            _accountEmails.SendAlreadyRegisteredAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>()).Returns(isSent);
            _accountEmails.SendPasswordResetAsync(Arg.Any<InvolverUser>(), Arg.Any<CancellationToken>()).Returns(isSent);
        }

        /// <summary>
        /// 送出註冊表單
        /// </summary>
        /// <param name="userName">用戶名</param>
        /// <param name="email">Email</param>
        /// <returns>頁面的回應，以及顯示的錯誤訊息</returns>
        private Task<(IActionResult Result, string[] Errors)> RegisterAsync(string userName, string email) => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new RegisterModel(
                r.UserManager, r.SignInManager, NullLogger<RegisterModel>.Instance, r.Context, _accountEmails, CreateConfiguration()));
            page.Input = new RegisterModel.InputModel { UserName = userName, Email = email, Password = _password, ConfirmPassword = _password };
            return (await page.OnPostAsync("/", CancellationToken.None), GetErrors(page));
        });

        /// <summary>
        /// 從外部登入回來後送出註冊表單
        /// </summary>
        /// <param name="email">填寫的 Email</param>
        /// <param name="verifiedEmail">外部登入服務驗證過的 Email；沒有時為 null</param>
        /// <returns>頁面的回應，以及顯示的錯誤訊息</returns>
        private Task<(IActionResult Result, string[] Errors)> ExternalRegisterAsync(string email, string? verifiedEmail = null)
        {
            _browser.ReturnFromExternalLogin(Provider, $"key-{email}", verifiedEmail);
            return _browser.SendAsync(async r =>
            {
                var page = r.Attach(new ExternalLoginModel(
                    r.SignInManager, r.UserManager, NullLogger<ExternalLoginModel>.Instance, _accountEmails, Substitute.For<IProfileSetupService>(),
                    new UserAccountService(r.Context, r.UserManager), CreateConfiguration()));
                page.Input = new ExternalLoginModel.InputModel { Email = email };
                return (await page.OnPostConfirmationAsync("/", CancellationToken.None), GetErrors(page));
            });
        }

        /// <summary>
        /// 送出忘記密碼表單
        /// </summary>
        /// <param name="email">Email</param>
        /// <returns>頁面的回應</returns>
        private Task<IActionResult> ForgotPasswordAsync(string email) => _browser.SendAsync(r =>
        {
            var page = r.Attach(new ForgotPasswordModel(r.UserManager, _accountEmails));
            page.Input = new ForgotPasswordModel.InputModel { Email = email };
            return page.OnPostAsync();
        });

        /// <summary>
        /// 用無效的驗證碼送出重設密碼表單
        /// </summary>
        /// <param name="email">Email</param>
        /// <returns>顯示的錯誤訊息</returns>
        private Task<string[]> ResetPasswordAsync(string email) => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new ResetPasswordModel(r.UserManager, r.Context));
            page.Input = new ResetPasswordModel.InputModel { Email = email, Password = _password, ConfirmPassword = _password, Code = "invalid" };
            await page.OnPostAsync();
            return GetErrors(page);
        });

        /// <summary>
        /// 開放註冊的設定
        /// </summary>
        /// <returns>設定</returns>
        private static IConfiguration CreateConfiguration() =>
            new ConfigurationBuilder().AddInMemoryCollection([new(RegistrationSettings.EnabledKey, "true")]).Build();

        /// <summary>
        /// 頁面顯示的錯誤訊息
        /// </summary>
        /// <param name="page">頁面</param>
        /// <returns>錯誤訊息</returns>
        private static string[] GetErrors(PageModel page) =>
            page.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToArray();
    }
}
