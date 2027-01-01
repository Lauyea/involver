using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services.Recommendations;

using Involver.Pages.Novels;
using Involver.Services;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Novels;

/// <summary>
/// 作品列表「依 In 幣排序」的測試：名次是快取的，但看不看得到每次都重新查詢
/// </summary>
[TestFixture]
public class IndexModelTests
{
    private const string AuthorId = "author";

    private SqliteTestDatabase _database = null!;
    private MemoryCache _cache = null!;

    [SetUp]
    public void SetUp()
    {
        _database = new SqliteTestDatabase();
        _cache = new MemoryCache(new MemoryCacheOptions());
        using var context = _database.CreateContext();
        context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
        context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
        for (var id = 1; id <= 4; id++)
        {
            context.Novels.Add(new Novel { NovelID = id, Title = $"小說 {id}", Introduction = "介紹", ProfileID = AuthorId, MonthlyCoins = id });
        }

        context.SaveChanges();
    }

    [TearDown]
    public void TearDown()
    {
        _database.Dispose();
        _cache.Dispose();
    }

    [TestCase("Incoin_desc", new[] { 4, 3, 2, 1 })]
    [TestCase("Incoin", new[] { 1, 2, 3, 4 })]
    public async Task OnGetAsync_SortedByCoins_ReturnsNovelsInOrder(string sortOrder, int[] expected)
    {
        Assert.That(await GetIdsAsync(sortOrder, userId: null), Is.EqualTo(expected));
    }

    [Test]
    public async Task OnGetAsync_WhenNovelBecomesHiddenAfterRanksAreCached_ShowsItOnlyToAuthor()
    {
        await GetIdsAsync("Incoin_desc", userId: null);
        using (var context = _database.CreateContext())
        {
            context.Novels.Single(n => n.NovelID == 4).Block = true;
            context.Novels.Single(n => n.NovelID == 3).IsDeleted = true;
            context.Novels.Single(n => n.NovelID == 2).Visibility = NovelVisibility.MembersOnly;
            context.SaveChanges();
        }

        Assert.That(await GetIdsAsync("Incoin_desc", userId: null), Is.EqualTo(new[] { 1 }));
        Assert.That(await GetIdsAsync("Incoin_desc", AuthorId), Is.EqualTo(new[] { 4, 1 }), "被封鎖的只有作者看得到，已刪除的與私人房間不列出");
    }

    [Test]
    public async Task OnGetAsync_SortedByCoinsWithSearch_ReturnsOnlyMatches()
    {
        Assert.That(await GetIdsAsync("Incoin_desc", userId: null, search: "小說 2"), Is.EqualTo(new[] { 2 }));
    }

    /// <summary>
    /// 打開作品列表
    /// </summary>
    /// <param name="sortOrder">排序</param>
    /// <param name="userId">觀看者；未登入時為 null</param>
    /// <param name="search">搜尋文字</param>
    /// <returns>列出的作品 ID，依顯示的順序</returns>
    private async Task<List<int>> GetIdsAsync(string sortOrder, string? userId, string? search = null)
    {
        await using var context = _database.CreateContext();
        var userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
        var settings = Substitute.For<IRecommendationSettingsService>();
        settings.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(new ActiveRecommendationSettings(new RecommendationSettings(), null));

        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());
        actionContext.RouteData.Values["page"] = "/Novels/Index";
        var urlHelper = Substitute.For<IUrlHelper>();
        urlHelper.ActionContext.Returns(actionContext);

        var page = new IndexModel(
            context,
            Substitute.For<IAuthorizationService>(),
            userManager,
            Substitute.For<IAchievementService>(),
            new CategoryService(context, _cache),
            new SeriesService(context),
            settings,
            _cache)
        {
            PageContext = new PageContext(actionContext),
            Url = urlHelper,
        };
        await page.OnGetAsync(null, null, sortOrder, null, search, null, CancellationToken.None);

        Assert.That(page.Novels.TotalCount, Is.EqualTo(page.Novels.Count));
        return page.Items.Select(i => i.Id).ToList();
    }
}
