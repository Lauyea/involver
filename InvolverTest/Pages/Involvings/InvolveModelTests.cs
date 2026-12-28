using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;

using Involver.Common;
using Involver.Pages.Involvings;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Involvings
{
    /// <summary>
    /// Involve 創作、文章與創作者頁面的測試：讀者可以 Involve，作者不能 Involve 自己
    /// </summary>
    [TestFixture]
    public class InvolveModelTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const int WorkId = 1;

        /// <summary>
        /// 會扣款的五個動作
        /// </summary>
        private static readonly string[] Actions =
        [
            "Novel.Single", "Novel.Monthly", "Article", "Creator.Single", "Creator.Monthly",
        ];

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            foreach (var (id, seqNo) in new[] { (AuthorId, 1), (ReaderId, 2) })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo, RealCoins = 1000 });
            }

            context.Novels.Add(new Novel { NovelID = WorkId, Title = "測試創作", Introduction = "介紹", ProfileID = AuthorId });
            context.Articles.Add(new Article { ArticleID = WorkId, Title = "測試文章", Content = "內容", ProfileID = AuthorId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCaseSource(nameof(Actions))]
        public async Task OnPost_WhenAuthorIsSelf_DoesNotChangeCoins(string action)
        {
            using (var context = _database.CreateContext())
            {
                var result = await PostAsync(context, action, AuthorId);

                Assert.That(result, Is.InstanceOf<PageResult>());
            }

            using var check = _database.CreateContext();
            var author = await check.Profiles.SingleAsync(p => p.ProfileID == AuthorId);
            Assert.Multiple(() =>
            {
                Assert.That(author.RealCoins, Is.EqualTo(1000m));
                Assert.That(author.MonthlyCoins, Is.Zero);
                Assert.That(check.CoinTransactions.Any(), Is.False);
                Assert.That(check.Involvings.Any(), Is.False);
                Assert.That(check.Follows.Any(), Is.False);
            });
        }

        [TestCaseSource(nameof(Actions))]
        public async Task OnPost_WhenReaderInvolves_SharesRevenueWithAuthor(string action)
        {
            using (var context = _database.CreateContext())
            {
                await PostAsync(context, action, ReaderId);
            }

            using var check = _database.CreateContext();
            var author = await check.Profiles.SingleAsync(p => p.ProfileID == AuthorId);
            var reader = await check.Profiles.SingleAsync(p => p.ProfileID == ReaderId);
            Assert.Multiple(() =>
            {
                Assert.That(reader.RealCoins, Is.LessThan(1000m));
                Assert.That(author.MonthlyCoins, Is.GreaterThan(0m));
                Assert.That(check.CoinTransactions.Count(t => t.CoinType == CoinType.CreatorIncome && t.CounterpartyProfileId == ReaderId), Is.EqualTo(1));
            });
        }

        /// <summary>
        /// 以指定的使用者送出一個 Involve 動作，In 幣使用真正的服務
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="action">動作，見 <see cref="Actions"/></param>
        /// <param name="userId">登入者 ID</param>
        /// <returns>頁面的回應</returns>
        private static async Task<IActionResult> PostAsync(ApplicationDbContext context, string action, string userId)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

            var achievements = Substitute.For<IAchievementService>();
            achievements.EvaluateAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<AchievementMetric>>(), Arg.Any<CancellationToken>())
                .Returns(_ => new List<Toast>());

            var authorization = Substitute.For<IAuthorizationService>();
            var coins = new CoinService(context);
            var input = new Involving { InvolverID = userId, Value = 100 };

            var novel = Prepare(new InvolveNovelModel(context, authorization, userManager, achievements, coins) { Involving = input });
            var article = Prepare(new InvolveArticleModel(context, authorization, userManager, achievements, coins) { Involving = input });
            var creator = Prepare(new InvolveCreatorModel(context, authorization, userManager, achievements, coins) { Involving = input });

            return action switch
            {
                "Novel.Single" => await novel.OnPostSingleInvolveAsync(WorkId, CancellationToken.None),
                "Novel.Monthly" => await novel.OnPostMonthlyInvolveAsync(WorkId, CancellationToken.None),
                "Article" => await article.OnPostAsync(WorkId, CancellationToken.None),
                "Creator.Single" => await creator.OnPostSingleInvolveAsync(AuthorId, CancellationToken.None),
                "Creator.Monthly" => await creator.OnPostMonthlyInvolveAsync(AuthorId, CancellationToken.None),
                _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
            };
        }

        /// <summary>
        /// 補上頁面需要的 HttpContext 與 TempData
        /// </summary>
        /// <typeparam name="T">頁面模型</typeparam>
        /// <param name="page">頁面</param>
        /// <returns>同一個頁面</returns>
        private static T Prepare<T>(T page)
            where T : PageModel
        {
            var httpContext = new DefaultHttpContext();
            page.PageContext = new PageContext { HttpContext = httpContext };
            page.TempData = new TempDataDictionary(httpContext, Substitute.For<ITempDataProvider>());
            return page;
        }
    }
}
