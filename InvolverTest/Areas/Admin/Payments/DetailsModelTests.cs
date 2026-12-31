using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;
using DataAccess.Models.StatisticalData;

using Involver.Areas.Admin.Pages.Payments;
using Involver.Services;
using Involver.Services.Admin;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using NUnit.Framework;

using PaymentRoles = Involver.Authorization.Payment.Payments;

namespace InvolverTest.Areas.Admin.Payments
{
    /// <summary>
    /// 後台訂單沖正的測試：付款狀態、累計上限與扣回
    /// </summary>
    [TestFixture]
    public class DetailsModelTests
    {
        private const string PayerId = "payer";
        private const string AdminId = "admin";
        private const int PaymentId = 1;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = PayerId, UserName = PayerId });
            context.Profiles.Add(new Profile { ProfileID = PayerId, UserName = PayerId, SeqNo = 1, RealCoins = 500 });
            context.Payments.Add(new Payment
            {
                PaymentID = PaymentId,
                InvolverID = PayerId,
                MerchantTradeNo = "T1",
                TradeAmt = 1000,
                RtnCode = 1,
                ReturnString = "1|OK",
            });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OnPostAdjust_WhenPaymentSucceeded_CreditsUpToTradeAmount()
        {
            await AdjustAsync(600);
            var message = await AdjustAsync(600);

            Assert.That(message, Does.StartWith("錯誤").And.Contain("超過訂單金額"));
            Assert.That(await GetRealCoinsAsync(), Is.EqualTo(1100m));
        }

        [TestCase("failed")]
        [TestCase("simulated")]
        [TestCase("voided")]
        [TestCase("unverified")]
        public async Task OnPostAdjust_WhenPaymentIsNotSettled_OnlyAllowsDebit(string state)
        {
            using (var setup = _database.CreateContext())
            {
                await setup.Payments.ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.RtnCode, state == "failed" ? 0 : 1)
                    .SetProperty(p => p.SimulatePaid, state == "simulated" ? 1 : 0)
                    .SetProperty(p => p.IsVoided, state == "voided")
                    .SetProperty(p => p.ReturnString, state == "unverified" ? "0|error" : "1|OK"));
            }

            var creditMessage = await AdjustAsync(100);

            Assert.That(creditMessage, Does.StartWith("錯誤").And.Contain("不能補發"));
            Assert.That(await GetRealCoinsAsync(), Is.EqualTo(500m));

            await AdjustAsync(-100);

            Assert.That(await GetRealCoinsAsync(), Is.EqualTo(400m));
        }

        /// <summary>
        /// 以金流管理員送出一筆沖正，In 幣使用真正的服務
        /// </summary>
        /// <param name="amount">調整金額</param>
        /// <returns>頁面顯示的訊息</returns>
        private async Task<string> AdjustAsync(decimal amount)
        {
            using var context = _database.CreateContext();
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(AdminId);
            var audit = Substitute.For<IAdminAuditService>();
            audit.AddAsync(Arg.Any<AdminAuditAction>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(new AdminAuditLog { ActorProfileId = AdminId, TargetType = "Payment" });

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, PaymentRoles.PaymentAdministratorsRole)], "Test");
            using var services = new ServiceCollection()
                .AddSingleton(Substitute.For<IObjectModelValidator>())
                .BuildServiceProvider();
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity), RequestServices = services };
            var page = new DetailsModel(context, new CoinService(context), audit, userManager)
            {
                Id = PaymentId,
                Adjust = new DetailsModel.AdjustInput { Amount = amount, Note = "測試" },
                PageContext = new PageContext { HttpContext = httpContext },
            };

            var result = await page.OnPostAdjustAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            return page.StatusMessage;
        }

        /// <summary>
        /// 付款用戶的實體 In 幣餘額
        /// </summary>
        /// <returns>餘額</returns>
        private async Task<decimal> GetRealCoinsAsync()
        {
            using var context = _database.CreateContext();
            return await context.Profiles.Where(p => p.ProfileID == PayerId).Select(p => p.RealCoins).SingleAsync();
        }
    }
}
