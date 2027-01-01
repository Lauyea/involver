using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity.Pages.Account;
using Involver.Services.Profiles;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using NUnit.Framework;

namespace InvolverTest.Pages
{
    [TestFixture]
    public class ConfirmEmailModelTests
    {
        private const string UserId = "user-1";
        private const string Token = "raw-identity-token";

        private UserManager<InvolverUser> _userManager = null!;
        private IProfileSetupService _profileSetup = null!;
        private InvolverUser _user = null!;

        [SetUp]
        public void SetUp()
        {
            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _profileSetup = Substitute.For<IProfileSetupService>();
            _user = new InvolverUser { Id = UserId, UserName = "newbie", Email = "newbie@example.com" };
            _userManager.FindByIdAsync(UserId).Returns(_user);
        }

        [Test]
        public async Task OnGetAsync_WithValidToken_ConfirmsAndCreatesProfile()
        {
            _userManager.ConfirmEmailAsync(_user, Token).Returns(IdentityResult.Success);
            var page = CreatePage();

            await page.OnGetAsync(UserId, Encode(Token), CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.True);
            Assert.That(page.WasAlreadyConfirmed, Is.False);
            Assert.That(page.IsProfileMissing, Is.False);
            await _profileSetup.Received(1).EnsureProfileAsync(_user, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnGetAsync_WhenProfileCreationFails_ConfirmsAndTellsMember()
        {
            _userManager.ConfirmEmailAsync(_user, Token).Returns(IdentityResult.Success);
            _profileSetup.EnsureProfileAsync(_user, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("database error"));
            var page = CreatePage();

            await page.OnGetAsync(UserId, Encode(Token), CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.True);
            Assert.That(page.IsProfileMissing, Is.True);
        }

        [Test]
        public async Task OnGetAsync_WhenTokenInvalid_DoesNotCreateProfile()
        {
            _userManager.ConfirmEmailAsync(_user, Token).Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidToken" }));
            var page = CreatePage();

            await page.OnGetAsync(UserId, Encode(Token), CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.False);
            await _profileSetup.DidNotReceiveWithAnyArgs().EnsureProfileAsync(default!, default);
        }

        [Test]
        public async Task OnGetAsync_WhenCodeIsNotBase64Url_DoesNotCreateProfile()
        {
            var page = CreatePage();

            await page.OnGetAsync(UserId, "%%%", CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.False);
            await _userManager.DidNotReceiveWithAnyArgs().ConfirmEmailAsync(default!, default!);
            await _profileSetup.DidNotReceiveWithAnyArgs().EnsureProfileAsync(default!, default);
        }

        [Test]
        public async Task OnGetAsync_WhenClickedAgainAfterConfirmation_ShowsAlreadyConfirmed()
        {
            _user.EmailConfirmed = true;
            var page = CreatePage();

            await page.OnGetAsync(UserId, Encode(Token), CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.True);
            Assert.That(page.WasAlreadyConfirmed, Is.True);
            await _userManager.DidNotReceiveWithAnyArgs().ConfirmEmailAsync(default!, default!);
            await _profileSetup.DidNotReceiveWithAnyArgs().EnsureProfileAsync(default!, default);
        }

        [Test]
        public async Task OnGetAsync_WhenUserNotFound_ShowsInvalidLink()
        {
            _userManager.FindByIdAsync("deleted-user").Returns((InvolverUser?)null);
            var page = CreatePage();

            await page.OnGetAsync("deleted-user", Encode(Token), CancellationToken.None);

            Assert.That(page.IsConfirmed, Is.False);
            await _profileSetup.DidNotReceiveWithAnyArgs().EnsureProfileAsync(default!, default);
        }

        /// <summary>
        /// 建立驗證 Email 的頁面
        /// </summary>
        /// <returns>頁面</returns>
        private ConfirmEmailModel CreatePage() => new(_userManager, _profileSetup, NullLogger<ConfirmEmailModel>.Instance);

        private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
    }
}
