using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Announcements;

[AllowAnonymous]
public class DetailsModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
IViewCountService viewCountService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public Article Announcement { get; set; }

    /// <summary>
    /// 標題下方的圖示按鈕列
    /// </summary>
    public ContentToolbarViewModel Toolbar { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Announcement = await Context.Articles
            .Include(a => a.Profile)
            .FirstOrDefaultAsync(a => a.ArticleID == id, cancellationToken);

        if (Announcement == null)
        {
            return NotFound();
        }

        // 觀看數以原子更新累加，避免併發時「讀出、改值、存回」掉計數；公告不計每日觀看數，與原本行為一致
        await viewCountService.AddArticleViewAsync(Announcement, countDaily: false, cancellationToken);

        var menu = new List<ContentMenuItem>();
        if ((await AuthorizationService.AuthorizeAsync(User, Announcement, ArticleOperations.Update)).Succeeded)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Announcement.ArticleID })));
        }

        if ((await AuthorizationService.AuthorizeAsync(User, Announcement, ArticleOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Announcement.ArticleID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            CommentCount = await Context.Comments.CountAsync(c => c.ArticleID == Announcement.ArticleID, cancellationToken),
            ShareType = "Article",
            ShareId = Announcement.ArticleID,
            ShareUrl = Url.Page("./Details", new { id = Announcement.ArticleID }),
            MenuItems = menu,
        };

        return Page();
    }
}