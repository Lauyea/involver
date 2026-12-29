using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Services;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Html;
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
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public Article Announcement { get; set; }

    /// <summary>
    /// 公告不公開的原因；只有發布者與管理者會看到
    /// </summary>
    public ContentStatusNotice StatusNotice { get; private set; }

    /// <summary>
    /// 標題下方的圖示按鈕列
    /// </summary>
    public ContentToolbarViewModel Toolbar { get; private set; }

    /// <summary>
    /// 公告內文的目錄（由內文的 h1～h6 產生），沒有標題時是空清單
    /// </summary>
    public List<TocItem> Toc { get; private set; }

    /// <summary>
    /// 消毒過、標題帶有錨點的內文，頁面輸出這份而不是原始的 Content
    /// </summary>
    public IHtmlContent ProcessedContent { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        // 文章與意見回饋存在同一張表，這一頁只顯示公告；看不到的人一律當作不存在
        Announcement = await Context.Articles
            .Include(a => a.Profile)
            .WhereReadable(User.ToContentViewer(UserManager.GetUserId(User)))
            .FirstOrDefaultAsync(a => a.ArticleID == id && a.Type == ArticleType.Announcement, cancellationToken);

        if (Announcement == null)
        {
            return NotFound();
        }

        StatusNotice = new ContentStatusNotice(Announcement.IsDeleted, Announcement.Block);

        // 目錄：與討論區文章頁一樣，先把換行轉成 <br />，再消毒並幫標題加上 id
        Toc = TableOfContentsHelper.Generate(Announcement.Content?.Replace("\r\n", "<br />"), out var processedContent);
        ProcessedContent = processedContent;

        // 觀看數由頁面上的 view-tracker.js 回報（/api/v1/views），爬蟲不會算進來
        // 已刪除的公告只能看，不能再編輯、封鎖或刪除一次
        var menu = new List<ContentMenuItem>();
        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Announcement, ArticleOperations.Update)).Succeeded)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Announcement.ArticleID })));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Announcement, ArticleOperations.Block)).Succeeded)
        {
            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Announcement.ArticleID }), Announcement.ArticleID, Announcement.Block));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Announcement, ArticleOperations.Delete)).Succeeded)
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

    /// <summary>
    /// 封鎖或解除封鎖公告（標題旁的選單送到這裡）
    /// </summary>
    /// <param name="id">公告的 ArticleID</param>
    /// <param name="block">是否封鎖</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到公告列表</returns>
    public async Task<IActionResult> OnPostAsync(int id, bool block, CancellationToken cancellationToken)
    {
        var announcement = await Context.Articles
            .FirstOrDefaultAsync(a => a.ArticleID == id && a.Type == ArticleType.Announcement && !a.IsDeleted, cancellationToken);

        if (announcement == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(User, announcement, ArticleOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        announcement.Block = block;
        await Context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Index");
    }
}