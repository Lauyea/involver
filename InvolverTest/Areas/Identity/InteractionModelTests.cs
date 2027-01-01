using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Areas.Identity.Pages.Profile;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity;

/// <summary>
/// 個人頁「互動紀錄」的測試：每則評論列出所在作品的標題，看不到的作品不列出
/// </summary>
[TestFixture]
public class InteractionModelTests
{
    private const string MemberId = "member";

    [Test]
    public async Task OnGetAsync_WithCommentsOnEachWorkType_ListsReadableWorksWithTitles()
    {
        using var database = new SqliteTestDatabase();
        await using (var setup = database.CreateContext())
        {
            var now = DateTime.Now;
            setup.Users.Add(new InvolverUser { Id = MemberId, UserName = MemberId });
            setup.Profiles.Add(new DataAccess.Models.Profile { ProfileID = MemberId, UserName = MemberId, SeqNo = 1 });
            setup.Novels.Add(new Novel { NovelID = 1, Title = "小說標題", Introduction = "介紹", ProfileID = MemberId });
            setup.Novels.Add(new Novel { NovelID = 2, Title = "被封鎖的小說", Introduction = "介紹", ProfileID = MemberId, Block = true });
            setup.Episodes.Add(new Episode { EpisodeID = 1, Title = "章節標題", Content = "內容", NovelID = 1, OwnerID = MemberId });
            setup.Articles.Add(new Article { ArticleID = 1, Title = "文章標題", Content = "內容", ProfileID = MemberId, Type = ArticleType.General });
            setup.Comments.AddRange(
                new Comment { Content = "一", ProfileID = MemberId, NovelID = 1, UpdateTime = now.AddMinutes(-1) },
                new Comment { Content = "二", ProfileID = MemberId, EpisodeID = 1, UpdateTime = now.AddMinutes(-2), Block = true },
                new Comment { Content = "三", ProfileID = MemberId, ArticleID = 1, UpdateTime = now.AddMinutes(-3) },
                new Comment { Content = "四", ProfileID = MemberId, NovelID = 2, UpdateTime = now.AddMinutes(-4) });
            await setup.SaveChangesAsync();
        }

        await using var context = database.CreateContext();
        var userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns((string?)null);
        var page = new InteractionModel(
            context, Substitute.For<IAuthorizationService>(), userManager, Substitute.For<IAchievementService>())
        {
            PageContext = new PageContext(new ActionContext(
                new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) }, new RouteData(), new PageActionDescriptor())),
        };

        var result = await page.OnGetAsync(MemberId, CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        Assert.That(
            page.Comments.Select(c => (c.Content, c.WorkTitle, c.Block)),
            Is.EqualTo(new[] { ("一", "小說標題", false), ("二", "章節標題", true), ("三", "文章標題", false) }));
    }
}
