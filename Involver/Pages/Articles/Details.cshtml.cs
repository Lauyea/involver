using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.Recommendation;
using DataAccess.Services;

using Involver.Authorization.Article;
using Involver.Authorization.Comment;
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
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Involver.Pages.Articles;

[AllowAnonymous]
public class DetailsModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
IMissionService missionService,
ISeriesService seriesService) : DI_BasePageModel(context, authorizationService, userManager, achievementService), IHasPageMeta
{
    /// <summary>
    /// 分享預覽卡與搜尋引擎用的資訊（Issue #297）
    /// </summary>
    public PageMeta PageMeta { get; private set; }

    public Article Article { get; set; }

    /// <summary>
    /// 登入者是這篇文章的作者；作者不能 Involve 自己，所以不顯示按鈕
    /// </summary>
    public bool IsAuthor { get; private set; }

    public List<TocItem> Toc { get; set; }

    /// <summary>
    /// 消毒過、標題帶有錨點的內文，頁面輸出這份而不是原始的 Content
    /// </summary>
    public IHtmlContent ProcessedContent { get; private set; }

    /// <summary>
    /// 文章不公開的原因；只有作者與管理者會看到
    /// </summary>
    public ContentStatusNotice StatusNotice { get; private set; }

    /// <summary>
    /// 系列與前後篇（Issue #241）
    /// </summary>
    public WorkSeriesInfo SeriesInfo { get; set; }

    /// <summary>
    /// 標題下方的圖示按鈕列
    /// </summary>
    public ContentToolbarViewModel Toolbar { get; private set; }

    /// <summary>
    /// 本文大約的閱讀時間（分鐘）
    /// </summary>
    public int ReadingMinutes { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        // 已刪除或被封鎖的文章，看不到的人一律當作不存在
        var currentUserId = UserManager.GetUserId(User);
        Article = await Context.Articles
            .Include(a => a.Profile)
            .Include(a => a.Tags)
            .WhereReadable(User.ToContentViewer(currentUserId))
            .FirstOrDefaultAsync(m => m.ArticleID == id, cancellationToken);

        if (Article == null)
        {
            return NotFound();
        }

        // 公告與意見回饋有自己的頁面；舊連結與通知可能指到這裡
        if (Article.Type != ArticleType.General)
        {
            return RedirectToPage(
                Article.Type == ArticleType.Announcement ? "/Announcements/Details" : "/Feedbacks/Details",
                new { id = Article.ArticleID });
        }

        IsAuthor = currentUserId != null && currentUserId == Article.ProfileID;
        StatusNotice = new ContentStatusNotice(Article.IsDeleted, Article.Block);

        // 不公開的文章只有作者與管理者看得到：不輸出文章內容，也不讓搜尋引擎收錄
        PageMeta = StatusNotice.IsHidden
            ? new PageMeta { Robots = PageMetaBuilder.PrivateRobots }
            : new PageMeta
            {
                Title = Article.Title,
                Description = PageMetaBuilder.Describe(Article.Content),
                ImageUrl = Article.ImageUrl,
                Type = "article",
                CanonicalPath = Url.Page("/Articles/Details", new { id = Article.ArticleID }),
            };

        //TOC
        string content = Article.Content;
        if (content != null)
        {
            content = content.Replace("\r\n", "<br />");
        }
        Toc = TableOfContentsHelper.Generate(content, out var processedContent);
        ProcessedContent = processedContent;

        // 觀看數與觀看紀錄由頁面上的 view-tracker.js 回報（/api/v1/views），爬蟲不會算進來
        if (currentUserId != null)
        {
            await AddViewerAsync(currentUserId, cancellationToken);
        }

        await CheckMissionWatchArticleAsync(cancellationToken);

        try
        {
            await Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!ArticleExists(Article.ArticleID))
            {
                return NotFound();
            }
            else
            {
                throw;
            }
        }

        SeriesInfo = await seriesService.GetWorkInfoAsync(RecommendationContentType.Article, Article.ArticleID, cancellationToken);

        await BuildToolbarAsync(cancellationToken);
        ReadingMinutes = ReadingTimeHelper.GetMinutes(Article.Content);

        // 「讀過的文章」指標依上面存的瀏覽紀錄計算，由回報觀看的 API 檢查
        return Page();
    }

    /// <summary>
    /// 記錄目前使用者看過這篇文章：已有紀錄就更新觀看時間，沒有就新增一筆（尚未存檔）。
    /// 直接以 (ProfileID, ArticleID) 查 ArticleViewers 那一筆，不載入所有看過的人。
    /// </summary>
    /// <param name="currentUserId">目前使用者 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// TODO: 之後可能要與 AddView 合併
    private async Task AddViewerAsync(string currentUserId, CancellationToken cancellationToken)
    {
        var articleViewer = await Context.Set<ArticleViewer>()
            .FirstOrDefaultAsync(v => v.ProfileID == currentUserId && v.ArticleID == Article.ArticleID, cancellationToken);

        if (articleViewer != null)
        {
            articleViewer.ViewDate = DateTime.Now;
        }
        else
        {
            Context.Set<ArticleViewer>().Add(new ArticleViewer
            {
                ProfileID = currentUserId,
                ArticleID = Article.ArticleID,
                ViewDate = DateTime.Now
            });
        }
    }

    /// <summary>
    /// 登入的會員看文章時，完成每週任務「看文章」
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task CheckMissionWatchArticleAsync(CancellationToken cancellationToken)
    {
        //Check mission:WatchArticle
        string userId = UserManager.GetUserId(User);
        if (userId != null)
        {
            // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            if (await missionService.CompleteAsync(userId, MissionType.WatchArticle, cancellationToken))
            {
                StatusMessage = MissionMessages.Completed(MissionType.WatchArticle);
            }
        }
    }

    private bool ArticleExists(int id)
    {
        return Context.Articles.Any(e => e.ArticleID == id);
    }

    /// <summary>
    /// 建立標題下方的按鈕列：評論數、分享，以及依權限出現的編輯、封鎖、刪除
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task BuildToolbarAsync(CancellationToken cancellationToken)
    {
        // 已刪除的文章只能看，不能再編輯、封鎖或刪除一次
        var menu = new List<ContentMenuItem>();
        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Update)).Succeeded)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Article.ArticleID })));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Block)).Succeeded)
        {
            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Article.ArticleID }), Article.ArticleID, Article.Block));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Article.ArticleID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            CommentCount = await Context.Comments.CountAsync(c => c.ArticleID == Article.ArticleID, cancellationToken),
            ShareType = "Article",
            ShareId = Article.ArticleID,
            ShareUrl = Url.Page("./Details", new { id = Article.ArticleID }),
            MenuItems = menu,
        };
    }

    public async Task<IActionResult> OnPostAsync(int id, bool block, CancellationToken cancellationToken = default)
    {
        var article = await Context.Articles.FirstOrDefaultAsync(
                                                  m => m.ArticleID == id && m.Type == ArticleType.General && !m.IsDeleted, cancellationToken);

        if (article == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(User, article,
                                    ArticleOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }
        // article 已被追蹤，SaveChanges 只會寫入 Block；呼叫 Update 會整列寫回，蓋掉期間累積的 In 幣
        article.Block = block;
        await Context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Index");
    }
}