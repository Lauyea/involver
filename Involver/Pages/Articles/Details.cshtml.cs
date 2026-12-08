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

using Involver.Authorization.Article;
using Involver.Authorization.Comment;
using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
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
IViewCountService viewCountService,
IMissionService missionService,
ISeriesService seriesService) : DI_BasePageModel(context, authorizationService, userManager, achievementService), IHasPageMeta
{
    /// <summary>
    /// 分享預覽卡與搜尋引擎用的資訊（Issue #297）
    /// </summary>
    public PageMeta PageMeta { get; private set; }

    public Article Article { get; set; }
    public List<TocItem> Toc { get; set; }
    public string ProcessedContent { get; set; }

    /// <summary>
    /// 系列與前後篇（Issue #241）；公告與意見回饋沒有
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

        Article = await Context.Articles
            .Include(a => a.Profile)
            .Include(a => a.Tags)
            .FirstOrDefaultAsync(m => m.ArticleID == id, cancellationToken);

        if (Article == null)
        {
            return NotFound();
        }

        //Check authorization
        var isAuthorized = User.IsInRole(Authorization.Article.Articles.ArticleManagersRole) ||
                       User.IsInRole(Authorization.Article.Articles.ArticleAdministratorsRole);

        var currentUserId = UserManager.GetUserId(User);

        if (!isAuthorized
            && currentUserId != Article.ProfileID
            && Article.Block)
        {
            return Forbid();
        }

        // 被封鎖或已刪除的文章只有作者與管理者看得到：不輸出文章內容，也不讓搜尋引擎收錄
        PageMeta = Article.Block || Article.IsDeleted
            ? new PageMeta { Robots = PageMetaBuilder.PrivateRobots }
            : new PageMeta
            {
                Title = Article.Title,
                Description = PageMetaBuilder.Describe(Article.Content),
                ImageUrl = Article.ImageUrl,
                Type = "article",
                // 公告與意見回饋也能從文章頁打開，canonical 指向它們自己的頁面，與 sitemap 一致
                CanonicalPath = Url.Page(Article.Type switch
                {
                    ArticleType.Announcement => "/Announcements/Details",
                    ArticleType.Feedback => "/Feedbacks/Details",
                    _ => "/Articles/Details",
                }, new { id = Article.ArticleID }),
            };

        //TOC
        string content = Article.Content;
        if (content != null)
        {
            content = content.Replace("\r\n", "<br />");
        }
        Toc = TableOfContentsHelper.Generate(content, out string processedContent);
        ProcessedContent = processedContent;

        var isNewView = await AddViewRecordAsync();

        if (currentUserId != null)
        {
            await AddViewer(currentUserId);
        }

        await CheckMissionWatchArticle();

        try
        {
            // 觀看紀錄與觀看數放在同一個交易，避免只寫入其中一邊
            await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);

            await Context.SaveChangesAsync(cancellationToken);

            if (isNewView)
            {
                await viewCountService.AddArticleViewAsync(Article, cancellationToken: cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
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

        if (Article.Type == ArticleType.General)
        {
            SeriesInfo = await seriesService.GetWorkInfoAsync(RecommendationContentType.Article, Article.ArticleID, cancellationToken);
        }

        await BuildToolbarAsync(cancellationToken);
        ReadingMinutes = ReadingTimeHelper.GetMinutes(Article.Content);

        var toasts = await AchievementService.EvaluateAsync(currentUserId, [AchievementMetric.ArticlesRead], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        return Page();
    }

    /// <summary>
    /// 記錄目前使用者看過這篇文章：已有紀錄就更新觀看時間，沒有就新增一筆（尚未存檔）。
    /// 直接以 (ProfileID, ArticleID) 查 ArticleViewers 那一筆，不載入所有看過的人。
    /// </summary>
    /// <param name="currentUserId">目前使用者 ID</param>
    /// TODO: 之後可能要與 AddView 合併
    private async Task AddViewer(string currentUserId)
    {
        var articleViewer = await Context.Set<ArticleViewer>()
            .FirstOrDefaultAsync(v => v.ProfileID == currentUserId && v.ArticleID == Article.ArticleID);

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
    /// 新增一筆觀看紀錄到 DbContext（尚未存檔）。一小時內同一使用者或工作階段已看過則不新增。
    /// </summary>
    /// <returns>有新增觀看紀錄回傳 true</returns>
    private async Task<bool> AddViewRecordAsync()
    {
        var sessionCookie = Request.Cookies["ViewSession"];
        var sessionId = "";

        if (sessionCookie == null)
        {
            sessionId = Guid.NewGuid().ToString();
            var cookieOptions = new CookieOptions
            {
                Expires = DateTime.Now.AddDays(1),
                HttpOnly = false, // 若要讓 JS 也能存取，設為 false
                Secure = true,    // 若只允許 HTTPS，設為 true
                SameSite = SameSiteMode.Lax
            };
            Response.Cookies.Append("ViewSession", sessionId, cookieOptions);
        }
        else
        {
            sessionId = sessionCookie;
        }

        var userId = UserManager.GetUserId(User);

        // Check if a view has been recorded recently (e.g., in the last hour) to prevent spamming views by refreshing.
        // This timespan can be adjusted.
        var recentViewExists = await Context.Views
            .Where(v => v.ArticleId == Article.ArticleID)
            .Where(v => (v.UserId != null && v.UserId == userId) || (v.SessionId == sessionId))
            .Where(v => v.CreateTime > DateTime.Now.AddHours(-1))
            .AnyAsync();

        if (recentViewExists)
        {
            return false; // A recent view was found, so don't record another one.
        }

        var view = new View
        {
            ArticleId = Article.ArticleID,
            UserId = userId,
            SessionId = sessionId,
            CreateTime = DateTime.Now
        };

        Context.Views.Add(view);

        // 觀看數在存檔後由 IViewCountService 原子累加，避免併發時「讀出、改值、存回」掉計數
        return true;
    }

    private async Task CheckMissionWatchArticle()
    {
        //Check mission:WatchArticle
        string UserID = UserManager.GetUserId(User);
        if (UserID != null)
        {
            // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            if (await missionService.CompleteAsync(UserID, MissionType.WatchArticle))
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
        var menu = new List<ContentMenuItem>();
        if ((await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Update)).Succeeded)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Article.ArticleID })));
        }

        if ((await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Block)).Succeeded)
        {
            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Article.ArticleID }), Article.ArticleID, Article.Block));
        }

        if ((await AuthorizationService.AuthorizeAsync(User, Article, ArticleOperations.Delete)).Succeeded)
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

    public async Task<IActionResult> OnPostAsync(int id, bool block)
    {
        var article = await Context.Articles.FirstOrDefaultAsync(
                                                  m => m.ArticleID == id);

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
        await Context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}