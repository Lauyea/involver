using System;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity.Pages.Account;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 重設密碼時解除帳號連結的外部登入
    /// </summary>
    [TestFixture]
    public class ResetPasswordModelTests
    {
        private const string UserId = "3c83f9c4-e435-4f92-afd5-926cf8ee0ffa";
        private const string OtherUserId = "7a1f0c52-4a52-4b77-9d52-0b6b7c0c6a10";

        private readonly string _password = $"Aa1!{Guid.NewGuid():N}";
        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _browser = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _browser = new IdentityTestBrowser(_database);
            foreach (var (id, name) in new[] { (UserId, "member"), (OtherUserId, "other") })
            {
                await _browser.SendAsync(async r =>
                {
                    var user = new InvolverUser { Id = id, UserName = name, Email = $"{name}@example.test", EmailConfirmed = true };
                    await r.UserManager.CreateAsync(user);
                    await r.UserManager.AddLoginAsync(user, new UserLoginInfo("Google", $"google-{name}", "Google"));
                    return await r.UserManager.AddLoginAsync(user, new UserLoginInfo("Facebook", $"facebook-{name}", "Facebook"));
                });
            }
        }

        [TearDown]
        public void TearDown()
        {
            _browser.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task ResetPassword_WhenSucceeded_RemovesExternalLoginsOfThatAccountOnly()
        {
            await _browser.SendAsync(async r =>
            {
                var user = await r.FindUserAsync(UserId);
                var page = r.Attach(new ResetPasswordModel(r.UserManager, r.Context));
                page.Input = new ResetPasswordModel.InputModel
                {
                    Email = user.Email,
                    Password = _password,
                    ConfirmPassword = _password,
                    Code = await r.UserManager.GeneratePasswordResetTokenAsync(user),
                };
                return await page.OnPostAsync();
            });

            Assert.That(await _browser.SendAsync(async r => await r.UserManager.CheckPasswordAsync(await r.FindUserAsync(UserId), _password)), Is.True);
            Assert.That(await CountLoginsAsync(), Is.Zero);
            Assert.That(await CountLoginsAsync(OtherUserId), Is.EqualTo(2));
        }

        [Test]
        public async Task ResetPassword_WithInvalidCode_KeepsExternalLogins()
        {
            await _browser.SendAsync(r =>
            {
                var page = r.Attach(new ResetPasswordModel(r.UserManager, r.Context));
                page.Input = new ResetPasswordModel.InputModel { Email = "member@example.test", Password = _password, ConfirmPassword = _password, Code = "invalid" };
                return page.OnPostAsync();
            });

            Assert.That((await _browser.SendAsync(r => r.FindUserAsync(UserId))).PasswordHash, Is.Null);
            Assert.That(await CountLoginsAsync(), Is.EqualTo(2));
        }

        /// <summary>
        /// 帳號連結的外部登入數量
        /// </summary>
        /// <param name="userId">帳號 ID</param>
        /// <returns>數量</returns>
        private Task<int> CountLoginsAsync(string userId = UserId) => _browser.SendAsync(async r => (await r.UserManager.GetLoginsAsync(await r.FindUserAsync(userId))).Count);
    }
}
