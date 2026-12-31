using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;
using DataAccess.Services.Recommendations;

using Involver.Areas.Admin.Pages;
using Involver.Services.Admin;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Admin
{
    /// <summary>
    /// 後台總覽（/Admin）：KPI 目標的進度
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

        [TestCase(7)]
        [TestCase(30)]
        [TestCase(90)]
        public async Task OnGetAsync_WithNewUsersTarget_CountsFromTargetPeriodStart(int days)
        {
            var yearStart = new DateTime(DateTime.Now.Year, 1, 1);
            using (var setup = _database.CreateContext())
            {
                // 今年 3 位（年初兩位、今天一位），去年 1 位
                AddUser(setup, 1, yearStart);
                AddUser(setup, 2, yearStart);
                AddUser(setup, 3, DateTime.Now);
                AddUser(setup, 4, yearStart.AddDays(-1));
                setup.KpiTargets.Add(new KpiTarget
                {
                    Metric = KpiMetric.NewUsers,
                    Period = KpiPeriod.Year,
                    PeriodStart = DateOnly.FromDateTime(yearStart),
                    TargetValue = 10,
                    UpdatedAt = DateTime.UtcNow,
                });
                await setup.SaveChangesAsync();
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context);
            page.Days = days;

            await page.OnGetAsync(CancellationToken.None);

            // 進度和畫面選的天數無關
            var card = page.Cards.Single(c => c.Label.EndsWith("新註冊", StringComparison.Ordinal));
            Assert.That(card.Target!.Percent, Is.EqualTo(30));
            Assert.That(card.Hint, Does.Contain("3 人"));
        }

        /// <summary>
        /// 新增會員
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="seqNo">序號</param>
        /// <param name="enrolledAt">註冊時間（伺服器時間）</param>
        private static void AddUser(ApplicationDbContext context, int seqNo, DateTime enrolledAt)
        {
            var id = $"user{seqNo}";
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo, EnrollmentDate = enrolledAt });
        }

        /// <summary>
        /// 建立總覽頁；登入者沒有任何細分的權限
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>頁面</returns>
        private static IndexModel CreatePage(ApplicationDbContext context)
        {
            var authorization = Substitute.For<IAuthorizationService>();
            authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>()).Returns(AuthorizationResult.Failed());
            var settings = Substitute.For<IRecommendationSettingsService>();
            settings.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(new ActiveRecommendationSettings(new RecommendationSettings(), 1));
            var anomalies = Substitute.For<IRecommendationAnomalyService>();
            anomalies.GetSpikesAsync(Arg.Any<RecommendationSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns([]);

            var url = Substitute.For<IUrlHelper>();
            url.ActionContext.Returns(new ActionContext { HttpContext = new DefaultHttpContext(), RouteData = new(), ActionDescriptor = new() });

            return new IndexModel(context, authorization, settings, anomalies)
            {
                PageContext = new PageContext { HttpContext = new DefaultHttpContext() },
                Url = url,
            };
        }
    }
}
