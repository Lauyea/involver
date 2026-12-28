using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Models.StatisticalData;

using Involver.Areas.Admin.Pages.Payments;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Areas.Admin.Payments
{
    /// <summary>
    /// 後台訂單列表的測試：本月 KPI 的金額加總
    /// </summary>
    [TestFixture]
    public class IndexModelTests
    {
        [Test]
        public async Task OnGetAsync_WhenMonthTotalExceedsIntRange_ShowsFullAmount()
        {
            using var database = new SqliteTestDatabase();
            using (var setup = database.CreateContext())
            {
                setup.Payments.AddRange(NewPayment(int.MaxValue), NewPayment(int.MaxValue));
                await setup.SaveChangesAsync();
            }

            using var context = database.CreateContext();
            var page = new IndexModel(context);

            await page.OnGetAsync(CancellationToken.None);

            Assert.That(page.Cards.Single(c => c.Label == "本月儲值金額").Value, Is.EqualTo(2m * int.MaxValue));
        }

        /// <summary>
        /// 一筆本月付款成功的訂單
        /// </summary>
        /// <param name="amount">金額</param>
        /// <returns>訂單</returns>
        private static Payment NewPayment(int amount) => new()
        {
            PaymentTime = DateTime.Now,
            RtnCode = 1,
            TradeAmt = amount,
        };
    }
}
