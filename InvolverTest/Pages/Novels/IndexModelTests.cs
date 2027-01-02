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
/// 作品列表的測試：依 In 幣排序時名次是快取的，但看不看得到每次都重新查詢；私人房間列給誰看
/// </summary>
[TestFixture]
public class IndexModelTests
{
    private const string AuthorId = "author";
    private const string MemberId = "member";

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
        Assert.That(await GetIdsAsync("Incoin_desc", AuthorId), Is.EqualTo(new[] { 4, 1, 2 }), "被封鎖的與私人房間只有作者看得到，已刪除的不列出；私人房間的 In 幣不計，排在最後");
        Assert.That(await GetIdsAsync("Incoin", AuthorId), Is.EqualTo(new[] { 1, 4, 2 }), "由少到多時，私人房間也排在最後");
    }

    /// <summary>
    /// 私人房間（2）只列給作者與成員；沒有加入的管理者與其他人一樣，從列表與總數都看不出來（Issue #488）
    /// </summary>
    /// <param name="userId">觀看者；未登入時為 null</param>
    /// <param name="isManager">是不是小說管理者</param>
    /// <param name="expected">列不列出私人房間</param>
    [TestCase(AuthorId, false, true)]
    [TestCase(MemberId, false, true)]
    [TestCase(MemberId, true, true)]
    [TestCase("stranger", false, false)]
    [TestCase("manager", true, false)]
    [TestCase(null, false, false)]
    public async Task OnGetAsync_WithPrivateNovel_ListsItOnlyToAuthorAndMembers(string? userId, bool isManager, bool expected)
    {
        MakePrivate(2);

        // 先讓加入了的管理者打開列表，確認他的總數不會被別人共用（GetIdsAsync 會比對總數）
        await GetIdsAsync(null, MemberId, isManager: true);

        Assert.That(await GetIdsAsync(null, userId, isManager: isManager), Is.EquivalentTo(expected ? new[] { 1, 2, 3, 4 } : [1, 3, 4]));
        Assert.That(await GetIdsAsync(null, userId, search: "小說 2", isManager: isManager), Is.EqualTo(expected ? new[] { 2 } : []));
    }

    /// <summary>
    /// 把作品改成私人房間，成員是 <see cref="MemberId"/>
    /// </summary>
    /// <param name="novelId">作品</param>
    private void MakePrivate(int novelId)
    {
        using var context = _database.CreateContext();
        context.Users.Add(new InvolverUser { Id = MemberId, UserName = MemberId });
        context.Profiles.Add(new Profile { ProfileID = MemberId, UserName = MemberId, SeqNo = 2 });
        context.Novels.Single(n => n.NovelID == novelId).Visibility = NovelVisibility.MembersOnly;
        context.NovelMembers.Add(new NovelMember { NovelId = novelId, ProfileId = MemberId });
        context.SaveChanges();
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
    /// <param name="isManager">是不是小說管理者</param>
    /// <returns>列出的作品 ID，依顯示的順序</returns>
    private async Task<List<int>> GetIdsAsync(string? sortOrder, string? userId, string? search = null, bool isManager = false)
    {
        await using var context = _database.CreateContext();
        var userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
        var settings = Substitute.For<IRecommendationSettingsService>();
        settings.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(new ActiveRecommendationSettings(new RecommendationSettings(), null));

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(isManager ? [new Claim(ClaimTypes.Role, Involver.Authorization.Novel.Novels.NovelManagersRole)] : [])),
        };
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
