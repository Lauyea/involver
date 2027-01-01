using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;

using Involver.Areas.Identity.Pages.Account;
using Involver.Services;
using Involver.Services.Email;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 註冊時的用戶名
    /// </summary>
    [TestFixture]
    public class RegisterModelTests
    {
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

        [TestCase("deleted-abc")]
        [TestCase("DELETED-abc")]
        public async Task OnPostAsync_WithReservedUserName_ReturnsErrorAndCreatesNoAccount(string userName)
        {
            var error = await RegisterAsync(userName);

            Assert.That(error, Is.EqualTo(UserAccountService.ReservedUserNameMessage));
            await using var context = _database.CreateContext();
            Assert.That(await context.Users.AnyAsync(), Is.False);
        }

        [Test]
        public async Task OnPostAsync_WithTooLongUserName_ReturnsErrorAndCreatesNoAccount()
        {
            var error = await RegisterAsync(new string('a', Parameters.UserNameLength + 1));

            Assert.That(error, Is.EqualTo(UserAccountService.UserNameTooLongMessage));
            await using var context = _database.CreateContext();
            Assert.That(await context.Users.AnyAsync(), Is.False);
        }

        [TestCase("deleted")]
        [TestCase("my-deleted-abc")]
        public async Task OnPostAsync_WithOtherUserName_CreatesAccount(string userName)
        {
            var error = await RegisterAsync(userName);

            Assert.That(error, Is.Null);
            await using var context = _database.CreateContext();
            Assert.That(await context.Users.AnyAsync(u => u.UserName == userName), Is.True);
        }

        /// <summary>
        /// 送出註冊表單
        /// </summary>
        /// <param name="userName">用戶名</param>
        /// <returns>用戶名欄位的錯誤；沒有錯誤時為 null</returns>
        private Task<string?> RegisterAsync(string userName) => _browser.SendAsync(async r =>
        {
            var password = $"Aa1!{Guid.NewGuid():N}";
            var page = r.Attach(new RegisterModel(
                r.UserManager,
                r.SignInManager,
                NullLogger<RegisterModel>.Instance,
                r.Context,
                Substitute.For<IAccountEmailService>(),
                new ConfigurationBuilder().AddInMemoryCollection([new(RegistrationSettings.EnabledKey, "true")]).Build()));
            page.Input = new RegisterModel.InputModel { UserName = userName, Email = "new@example.test", Password = password, ConfirmPassword = password };
            await page.OnPostAsync("/", CancellationToken.None);
            return page.ModelState.TryGetValue("Input.UserName", out var entry) ? entry.Errors[0].ErrorMessage : null;
        });
    }
}
