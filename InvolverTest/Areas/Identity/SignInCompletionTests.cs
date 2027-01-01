using System;
using System.Buffers.Binary;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;

using Involver.Areas.Identity;
using Involver.Areas.Identity.Pages.Account;
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 登入成功之後的處理：每一種登入方式都要執行
    /// </summary>
    [TestFixture]
    public class SignInCompletionTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string UserName = "member";
        private const string Provider = "Google";
        private const string ProviderKey = "google-key";
        private const string ReturnUrl = "/Novels/Details/1";

        private static readonly DateTime OldLoginTime = new(2020, 1, 1);

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
            await _browser.SendAsync(async r =>
            {
                var user = new InvolverUser { Id = UserId, UserName = UserName, Email = "member@example.test", EmailConfirmed = true };
                await r.UserManager.CreateAsync(user, _password);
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
        public async Task PasswordLogin_WhenSucceeded_CompletesSignIn()
        {
            await AddProfileAsync();

            await AssertCompletedAsync(await LoginWithPasswordAsync());
        }

        [Test]
        public async Task ExternalLogin_WhenSucceeded_CompletesSignIn()
        {
            await AddProfileAsync();
            _browser.ReturnFromExternalLogin(Provider, ProviderKey);

            await AssertCompletedAsync(await _browser.SendAsync(r => CreateExternalLoginPage(r).OnGetCallbackAsync(ReturnUrl)));
        }

        [Test]
        public async Task AuthenticatorLogin_WhenSucceeded_CompletesSignIn()
        {
            await AddProfileAsync();
            var (authenticatorKey, _) = await EnableTwoFactorAsync();

            var firstStep = await LoginWithPasswordAsync();
            Assert.That(firstStep, Is.InstanceOf<RedirectToPageResult>());
            Assert.That((await GetProfileAsync())!.LastTimeLogin, Is.EqualTo(OldLoginTime));

            await AssertCompletedAsync(await _browser.SendAsync(r =>
            {
                var page = r.Attach(new LoginWith2faModel(r.SignInManager, NullLogger<LoginWith2faModel>.Instance, r.CreateSignInCompletion()));
                page.Input = new LoginWith2faModel.InputModel { TwoFactorCode = CreateAuthenticatorCode(authenticatorKey) };
                return page.OnPostAsync(rememberMe: false, ReturnUrl);
            }));
        }

        [Test]
        public async Task RecoveryCodeLogin_WhenSucceeded_CompletesSignIn()
        {
            await AddProfileAsync();
            var (_, recoveryCode) = await EnableTwoFactorAsync();
            await LoginWithPasswordAsync();

            await AssertCompletedAsync(await _browser.SendAsync(r =>
            {
                var page = r.Attach(new LoginWithRecoveryCodeModel(r.SignInManager, NullLogger<LoginWithRecoveryCodeModel>.Instance, r.CreateSignInCompletion()));
                page.Input = new LoginWithRecoveryCodeModel.InputModel { RecoveryCode = recoveryCode };
                return page.OnPostAsync(ReturnUrl);
            }));
        }

        [Test]
        public async Task ExternalRegister_WithEmailVerifiedByProvider_CreatesProfileAndSignsIn()
        {
            const string newEmail = "new@example.test";
            _browser.ReturnFromExternalLogin(Provider, "new-key", newEmail);

            var result = await _browser.SendAsync(r =>
            {
                var page = CreateExternalLoginPage(r);
                page.Input = new ExternalLoginModel.InputModel { Email = newEmail };
                return page.OnPostConfirmationAsync(ReturnUrl);
            });

            Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo(ReturnUrl));
            Assert.That(_browser.IsSignedIn, Is.True);
            await using var context = _database.CreateContext();
            var profile = await context.Profiles.AsNoTracking().SingleAsync(p => p.UserName == "new");
            Assert.That(profile.VirtualCoins, Is.EqualTo(ProfileSetupService.SignUpBonus + Parameters.MissionAwardCoins));
            Assert.That(profile.CanChangeUserName, Is.True);
        }

        [Test]
        public async Task CompleteAsync_WhenConfirmedAccountHasNoProfile_CreatesProfile()
        {
            var result = await LoginWithPasswordAsync();

            Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo(ReturnUrl));
            Assert.That((await GetProfileAsync())!.VirtualCoins, Is.EqualTo(ProfileSetupService.SignUpBonus + Parameters.MissionAwardCoins));
        }

        [Test]
        public async Task CompleteAsync_WhenEmailIsUnconfirmed_DoesNotCreateProfile()
        {
            await using (var context = _database.CreateContext())
            {
                await context.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false));
            }

            await LoginWithPasswordAsync();

            Assert.That(await GetProfileAsync(), Is.Null);
        }

        [Test]
        public async Task CompleteAsync_WhenProfileCannotBeCreated_ReturnsHomeWithMessage()
        {
            var profileSetup = Substitute.For<IProfileSetupService>();
            profileSetup.EnsureProfileAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("database error"));

            var (url, message) = await CompleteAsync(r => new SignInCompletion(
                r.Context, profileSetup, Substitute.For<IMissionService>(), Substitute.For<IAchievementService>(), NullLogger<SignInCompletion>.Instance));

            Assert.That(url, Is.EqualTo("/"));
            Assert.That(message, Is.EqualTo(SignInCompletion.ProfileMissingMessage));
        }

        [Test]
        public async Task CompleteAsync_WhenMissionFails_StillChecksAchievementsAndReturns()
        {
            await AddProfileAsync();
            var missionService = Substitute.For<IMissionService>();
            missionService.CompleteAsync(default!, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("database error"));
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(default, default!, default).ReturnsForAnyArgs([]);

            var (url, _) = await CompleteAsync(r => new SignInCompletion(
                r.Context, Substitute.For<IProfileSetupService>(), missionService, achievementService, NullLogger<SignInCompletion>.Instance));

            Assert.That(url, Is.EqualTo(ReturnUrl));
            await achievementService.Received(1).EvaluateAsync(UserId, AchievementTriggers.Login, Arg.Any<CancellationToken>());
        }

        [TestCase("https://example.test/")]
        [TestCase("//example.test/")]
        [TestCase("/\\example.test/")]
        [TestCase(null)]
        public async Task CompleteAsync_WithoutLocalReturnUrl_ReturnsHome(string? returnUrl)
        {
            await AddProfileAsync();

            var (url, _) = await CompleteAsync(r => r.CreateSignInCompletion(), returnUrl);

            Assert.That(url, Is.EqualTo("/"));
        }

        [Test]
        public async Task PasswordLogin_WhenFailed_KeepsReturnUrl()
        {
            var returnUrl = await _browser.SendAsync(async r =>
            {
                var page = CreateLoginPage(r);
                page.Input = new LoginModel.InputModel { Username = UserName, Password = "wrong" };
                await page.OnPostAsync(ReturnUrl);
                return page.ReturnUrl;
            });

            Assert.That(returnUrl, Is.EqualTo(ReturnUrl));
        }

        [Test]
        public async Task AuthenticatorLogin_WhenFailed_KeepsReturnUrlAndRememberMe()
        {
            await EnableTwoFactorAsync();
            await LoginWithPasswordAsync();

            var (returnUrl, rememberMe) = await _browser.SendAsync(async r =>
            {
                var page = r.Attach(new LoginWith2faModel(r.SignInManager, NullLogger<LoginWith2faModel>.Instance, r.CreateSignInCompletion()));
                page.Input = new LoginWith2faModel.InputModel { TwoFactorCode = "invalid" };
                await page.OnPostAsync(rememberMe: true, ReturnUrl);
                return (page.ReturnUrl, page.RememberMe);
            });

            Assert.That(returnUrl, Is.EqualTo(ReturnUrl));
            Assert.That(rememberMe, Is.True);
        }

        /// <summary>
        /// 直接執行登入後的處理
        /// </summary>
        /// <param name="create">建立登入後的處理</param>
        /// <param name="returnUrl">登入前的頁面</param>
        /// <returns>導向的網址，以及下一頁顯示的訊息</returns>
        private Task<(string Url, string? Message)> CompleteAsync(Func<IdentityTestRequest, SignInCompletion> create, string? returnUrl = ReturnUrl) => _browser.SendAsync(async r =>
        {
            var page = r.Attach(new LoginWith2faModel(r.SignInManager, NullLogger<LoginWith2faModel>.Instance, Substitute.For<ISignInCompletion>()));
            var result = await create(r).CompleteAsync(page, await r.FindUserAsync(UserId), returnUrl);
            return (((LocalRedirectResult)result).Url, page.TempData["StatusMessage"] as string);
        });

        /// <summary>
        /// 確認已經登入、回到原本的頁面，而且更新了登入時間並領到每日登入的獎勵
        /// </summary>
        /// <param name="result">登入頁的回應</param>
        private async Task AssertCompletedAsync(IActionResult result)
        {
            Assert.That(((LocalRedirectResult)result).Url, Is.EqualTo(ReturnUrl));
            Assert.That(_browser.IsSignedIn, Is.True);
            var profile = (await GetProfileAsync())!;
            Assert.That(profile.LastTimeLogin, Is.GreaterThan(OldLoginTime));
            Assert.That(profile.VirtualCoins, Is.EqualTo(Parameters.MissionAwardCoins));
        }

        /// <summary>
        /// 建立 Profile，登入時間是很久以前，沒有 In 幣
        /// </summary>
        private async Task AddProfileAsync()
        {
            await using var context = _database.CreateContext();
            context.Profiles.Add(new Profile
            {
                ProfileID = UserId,
                UserName = UserName,
                LastTimeLogin = OldLoginTime,
                Missions = new Missions { ProfileID = UserId },
            });
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 讀出會員的 Profile
        /// </summary>
        /// <returns>Profile；沒有時為 null</returns>
        private async Task<Profile?> GetProfileAsync()
        {
            await using var context = _database.CreateContext();
            return await context.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.ProfileID == UserId);
        }

        /// <summary>
        /// 用密碼登入
        /// </summary>
        /// <returns>登入頁的回應</returns>
        private Task<IActionResult> LoginWithPasswordAsync() => _browser.SendAsync(r =>
        {
            var page = CreateLoginPage(r);
            page.Input = new LoginModel.InputModel { Username = UserName, Password = _password };
            return page.OnPostAsync(ReturnUrl);
        });

        /// <summary>
        /// 建立登入頁
        /// </summary>
        /// <param name="request">請求</param>
        /// <returns>頁面</returns>
        private static LoginModel CreateLoginPage(IdentityTestRequest request) => request.Attach(new LoginModel(
            request.SignInManager, NullLogger<LoginModel>.Instance, request.CreateSignInCompletion(), Substitute.For<IWebHostEnvironment>()));

        /// <summary>
        /// 開啟兩步驟驗證
        /// </summary>
        /// <returns>驗證器的金鑰與一組復原碼</returns>
        private Task<(string AuthenticatorKey, string RecoveryCode)> EnableTwoFactorAsync() => _browser.SendAsync(async r =>
        {
            var user = await r.FindUserAsync(UserId);
            await r.UserManager.ResetAuthenticatorKeyAsync(user);
            await r.UserManager.SetTwoFactorEnabledAsync(user, true);
            var recoveryCodes = await r.UserManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 1);
            return ((await r.UserManager.GetAuthenticatorKeyAsync(user))!, recoveryCodes!.Single());
        });

        /// <summary>
        /// 算出驗證器 App 目前顯示的驗證碼（RFC 6238，30 秒、6 位數）
        /// </summary>
        /// <param name="authenticatorKey">Base32 編碼的金鑰</param>
        /// <returns>驗證碼</returns>
        private static string CreateAuthenticatorCode(string authenticatorKey)
        {
            const string base32Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            var bits = string.Concat(authenticatorKey.Select(c => Convert.ToString(base32Characters.IndexOf(c), 2).PadLeft(5, '0')));
            var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();

            var counter = new byte[sizeof(long)];
            BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
            var hash = HMACSHA1.HashData(key, counter);
            var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF)) & int.MaxValue;
            return (number % 1_000_000).ToString("D6");
        }

        /// <summary>
        /// 建立外部登入頁
        /// </summary>
        /// <param name="request">請求</param>
        /// <returns>頁面</returns>
        private static ExternalLoginModel CreateExternalLoginPage(IdentityTestRequest request) => request.Attach(new ExternalLoginModel(
            request.SignInManager,
            request.UserManager,
            NullLogger<ExternalLoginModel>.Instance,
            Substitute.For<IAccountEmailService>(),
            new UserAccountService(request.Context, request.UserManager),
            request.CreateSignInCompletion(),
            new ConfigurationBuilder().AddInMemoryCollection([new(RegistrationSettings.EnabledKey, "true")]).Build()));
    }
}
