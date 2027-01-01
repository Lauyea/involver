using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Pages.Novels;
using Involver.Services;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Novels;

/// <summary>
/// 作品頁（/Novels/Details）匯出 Markdown 的權限測試
/// </summary>
[TestFixture]
public class DetailsModelTests
{
    private const string AuthorId = "author";
    private const string MemberId = "member";
    private const int NovelId = 1;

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

    /// <summary>
    /// 以指定的身分匯出測試小說
    /// </summary>
    /// <param name="userId">會員 ID；未登入時為 null</param>
    /// <returns>回應</returns>
    private async Task<IActionResult> GetMarkdownAsync(string? userId)
    {
        var userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

        using var context = _database.CreateContext();
        var page = new DetailsModel(
            context,
            Substitute.For<IAuthorizationService>(),
            userManager,
            Substitute.For<IAchievementService>(),
            Substitute.For<ISeriesService>(),
            Substitute.For<ISideStoryService>(),
            Substitute.For<ICharacterRecruitmentService>(),
            Substitute.For<IRelatedContentService>(),
            Substitute.For<INovelMemberService>(),
            _exportService)
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) } },
        };
        return await page.OnGetMarkdownAsync(NovelId, CancellationToken.None);
    }
}
