using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models.Dashboard;

using Involver.Areas.Admin.Pages.Targets;
using Involver.Services.Admin;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Admin.Targets
{
    /// <summary>
    /// 後台 KPI 目標（/Admin/Targets）：可以設定的日期範圍，以及已經存在的很遠的日期
    /// </summary>
    [TestFixture]
    public class IndexModelTests
    {
        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(0, 0, true)]
        [TestCase(KpiTargetPeriods.MaxYearsFromToday, 0, true)]
        [TestCase(-KpiTargetPeriods.MaxYearsFromToday, 0, true)]
        [TestCase(KpiTargetPeriods.MaxYearsFromToday, 1, false)]
        [TestCase(-KpiTargetPeriods.MaxYearsFromToday, -1, false)]
        public async Task OnPostSaveAsync_WithDate_SavesOnlyWithinAllowedRange(int years, int days, bool isSaved)
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context);
            page.Input.Date = page.Today.AddYears(years).AddDays(days);
            page.Input.TargetValue = 100;

            var result = await page.OnPostSaveAsync(CancellationToken.None);

            Assert.That(result, isSaved ? Is.InstanceOf<RedirectToPageResult>() : Is.InstanceOf<PageResult>());
            Assert.That(page.ModelState.ContainsKey("Input.Date"), Is.EqualTo(!isSaved));
            using var check = _database.CreateContext();
            Assert.That(await check.KpiTargets.CountAsync(), Is.EqualTo(isSaved ? 1 : 0));
        }

        [Test]
        public async Task OnGetAsync_WhenTargetStartsInLastSupportedPeriod_ListsIt()
        {
            using (var setup = _database.CreateContext())
            {
                setup.KpiTargets.Add(new KpiTarget
                {
                    Metric = KpiMetric.NewUsers,
                    Period = KpiPeriod.Year,
                    PeriodStart = new DateOnly(9999, 1, 1),
                    TargetValue = 100,
                    UpdatedAt = DateTime.UtcNow,
                });
                await setup.SaveChangesAsync();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context);

            await page.OnGetAsync(CancellationToken.None);

            Assert.That(page.ActiveTargets.Select(t => t.PeriodStart.Year), Is.EqualTo(new[] { 9999 }));
        }

        /// <summary>
        /// 建立登入中的 KPI 目標頁
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>頁面</returns>
        private static IndexModel CreatePage(ApplicationDbContext context)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);

            return new IndexModel(context, userManager, Substitute.For<IAdminAuditService>())
            {
                PageContext = new PageContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity("Test")) },
                },
            };
        }
    }
}
