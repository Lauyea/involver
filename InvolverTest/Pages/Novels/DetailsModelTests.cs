using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Pages.Novels;
using Involver.Services;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Novels;

/// <summary>
/// 作品頁（/Novels/Details）的測試：匯出 Markdown 的權限、觀看者紀錄
/// </summary>
[TestFixture]
public class DetailsModelTests
{
    private const string AuthorId = "author";
    private const string MemberId = "member";
    private const int NovelId = 1;

    /// <summary>
    /// 測試資料裡既有的觀看時間
    /// </summary>
    private static readonly DateTime OldViewDate = new(2026, 1, 1);

    private SqliteTestDatabase _database = null!;
    private INovelExportService _exportService = null!;

    [SetUp]
    public void SetUp()
    {
        _database = new SqliteTestDatabase();
        using var context = _database.CreateContext();
        context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
        context.Users.Add(new InvolverUser { Id = MemberId, UserName = MemberId });
        context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
        context.Profiles.Add(new Profile { ProfileID = MemberId, UserName = MemberId, SeqNo = 2 });
        context.Novels.Add(new Novel { NovelID = NovelId, Title = "測試/小說", Introduction = "介紹", ProfileID = AuthorId, Visibility = NovelVisibility.MembersOnly });
        context.NovelMembers.Add(new NovelMember { NovelId = NovelId, ProfileId = MemberId });
        context.SaveChanges();

        _exportService = Substitute.For<INovelExportService>();
        _exportService.ExportAsync(Arg.Any<Novel>(), Arg.Any<CancellationToken>()).Returns("# 匯出");
    }

    [TearDown]
    public void TearDown()
    {
        _database.Dispose();
    }

    [Test]
    public async Task OnGetMarkdownAsync_ByAuthor_ReturnsMarkdownFile()
    {
        var result = await GetMarkdownAsync(AuthorId);

        Assert.That(result, Is.InstanceOf<FileContentResult>());
        var file = (FileContentResult)result;
        Assert.That(Encoding.UTF8.GetString(file.FileContents), Is.EqualTo("# 匯出"));
        Assert.That(file.FileDownloadName, Is.EqualTo("測試_小說-匯出.md"));
    }

    [Test]
    public async Task OnGetMarkdownAsync_ByMember_ReturnsForbid()
    {
        var result = await GetMarkdownAsync(MemberId);

        Assert.That(result, Is.InstanceOf<ForbidResult>());
        await _exportService.DidNotReceiveWithAnyArgs().ExportAsync(default!, default);
    }

    [TestCase("stranger")]
    [TestCase(null)]
    public async Task OnGetMarkdownAsync_WhenPrivateNovelIsNotReadable_ReturnsNotFound(string? userId)
    {
        var result = await GetMarkdownAsync(userId);

        Assert.That(result, Is.InstanceOf<NotFoundResult>());
        await _exportService.DidNotReceiveWithAnyArgs().ExportAsync(default!, default);
    }

    [Test]
    public async Task OnGetAsync_OnFirstVisit_AddsViewerRecord()
    {
        using var context = _database.CreateContext();

        var result = await CreatePage(context, MemberId).OnGetAsync(NovelId, null, null, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        Assert.That(GetViewDates(), Is.EqualTo(new[] { DateTime.Now }).Within(TimeSpan.FromMinutes(1)));
    }

    [Test]
    public async Task OnGetAsync_OnLaterVisit_UpdatesViewDate()
    {
        using var context = _database.CreateContext();
        AddViewer(context);
        context.SaveChanges();

        var result = await CreatePage(context, MemberId).OnGetAsync(NovelId, null, null, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        Assert.That(GetViewDates(), Is.EqualTo(new[] { DateTime.Now }).Within(TimeSpan.FromMinutes(1)));
    }

    // 兩個請求都查不到紀錄，另一個先新增
    [Test]
    public async Task OnGetAsync_WhenAnotherRequestAddsViewerFirst_StillShowsPage()
    {
        using var context = _database.CreateContextWithChangeBeforeSave(AddViewer);

        var result = await CreatePage(context, MemberId).OnGetAsync(NovelId, null, null, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        Assert.That(GetViewDates(), Is.EqualTo(new[] { OldViewDate }));
    }

    [Test]
    public async Task OnGetAsync_WhenAnonymous_DoesNotAddViewerRecord()
    {
        using (var setup = _database.CreateContext())
        {
            setup.Novels.Single().Visibility = NovelVisibility.Public;
            setup.SaveChanges();
        }

        using var context = _database.CreateContext();
        var result = await CreatePage(context, null).OnGetAsync(NovelId, null, null, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        Assert.That(GetViewDates(), Is.Empty);
    }

    /// <summary>
    /// 在私人房間讀完第一章，主要按鈕接到第二章；改成公開後重新打開第一章（還沒讀完），進度也不會倒退（Issue #488）
    /// </summary>
    /// <param name="hasPublicRead">有沒有公開後的紀錄</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnGetAsync_AfterReadingInPrivateNovel_ContinuesWithNextEpisode(bool hasPublicRead)
    {
        using (var setup = _database.CreateContext())
        {
            for (var id = 1; id <= 2; id++)
            {
                setup.Episodes.Add(new Episode { EpisodeID = id, Title = $"第 {id} 章", Content = "內容", NovelID = NovelId, OwnerID = AuthorId });
            }

            setup.EpisodeReads.Add(new EpisodeRead { ProfileId = MemberId, EpisodeId = 1, IsPrivate = true, LastReadAt = OldViewDate, ReachedEnd = true, ReachedEndAt = OldViewDate });
            if (hasPublicRead)
            {
                setup.Novels.Single().Visibility = NovelVisibility.Public;
                setup.EpisodeReads.Add(new EpisodeRead { ProfileId = MemberId, EpisodeId = 1, LastReadAt = OldViewDate.AddDays(1) });
            }

            setup.SaveChanges();
        }

        using var context = _database.CreateContext();
        var page = CreatePage(context, MemberId);
        await page.OnGetAsync(NovelId, null, null, CancellationToken.None);

        Assert.That((page.ReadLabel, page.ReadEpisodeId), Is.EqualTo(("繼續閱讀", (int?)2)));
    }

    /// <summary>
    /// 新增一筆會員看過測試小說的紀錄（尚未存檔）
    /// </summary>
    /// <param name="context">DbContext</param>
    private static void AddViewer(ApplicationDbContext context)
    {
        context.Set<NovelViewer>().Add(new NovelViewer { SeqNo = 1, ProfileID = MemberId, NovelID = NovelId, ViewDate = OldViewDate });
    }

    /// <summary>
    /// 讀出測試小說所有觀看者紀錄的時間
    /// </summary>
    /// <returns>觀看時間</returns>
    private DateTime[] GetViewDates()
    {
        using var context = _database.CreateContext();
        return context.Set<NovelViewer>().Select(v => v.ViewDate).ToArray();
    }

    /// <summary>
    /// 以指定的身分匯出測試小說
    /// </summary>
    /// <param name="userId">會員 ID；未登入時為 null</param>
    /// <returns>回應</returns>
    private async Task<IActionResult> GetMarkdownAsync(string? userId)
    {
        using var context = _database.CreateContext();
        return await CreatePage(context, userId).OnGetMarkdownAsync(NovelId, CancellationToken.None);
    }

    /// <summary>
    /// 建立以指定身分打開的作品頁
    /// </summary>
    /// <param name="context">DbContext</param>
    /// <param name="userId">會員 ID；未登入時為 null</param>
    /// <returns>頁面</returns>
    private DetailsModel CreatePage(ApplicationDbContext context, string? userId)
    {
        var userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

        var authorizationService = Substitute.For<IAuthorizationService>();
        authorizationService.AuthorizeAsync(default!, default, default(IEnumerable<IAuthorizationRequirement>)!)
            .ReturnsForAnyArgs(AuthorizationResult.Failed());

        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        var routeData = new RouteData();
        routeData.Values["page"] = "/Novels/Details"; // 相對的頁面名稱（./Edit）要知道目前是哪一頁
        var urlHelper = Substitute.For<IUrlHelper>();
        urlHelper.ActionContext.Returns(new ActionContext(httpContext, routeData, new PageActionDescriptor()));

        return new DetailsModel(
            context,
            authorizationService,
            userManager,
            Substitute.For<IAchievementService>(),
            Substitute.For<ISeriesService>(),
            Substitute.For<ISideStoryService>(),
            Substitute.For<ICharacterRecruitmentService>(),
            Substitute.For<IRelatedContentService>(),
            Substitute.For<INovelMemberService>(),
            _exportService)
        {
            PageContext = new PageContext { HttpContext = httpContext },
            Url = urlHelper,
        };
    }
}
