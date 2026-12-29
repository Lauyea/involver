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
using DataAccess.Models.StatisticalData;
using DataAccess.Services;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels;
using Involver.Models.ViewModels.Lists;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Feedbacks;

[AllowAnonymous]
public class DetailsModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
INotificationSetter notificationSetter,
IAchievementService achievementService,
ICoinService coinService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public Article Feedback { get; set; }
    public string UserID { get; set; }

    /// <summary>
    /// 意見不公開的原因；只有作者與管理者會看到
    /// </summary>
    public ContentStatusNotice StatusNotice { get; private set; }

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

        UserID = UserManager.GetUserId(User);

        // 文章與公告存在同一張表，這一頁只顯示意見回饋；看不到的人一律當作不存在
        Feedback = await Context.Articles
            .Include(f => f.Profile)
            .WhereReadable(User.ToContentViewer(UserID))
            .FirstOrDefaultAsync(f => f.ArticleID == id && f.Type == ArticleType.Feedback, cancellationToken);

        if (Feedback == null)
        {
            return NotFound();
        }

        StatusNotice = new ContentStatusNotice(Feedback.IsDeleted, Feedback.Block);

        // 已刪除的意見只能看，不能再編輯、封鎖或刪除一次
        var menu = new List<ContentMenuItem>();
        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Feedback, ArticleOperations.Update)).Succeeded)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Feedback.ArticleID })));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Feedback, ArticleOperations.Block)).Succeeded)
        {
            if (Feedback.Accept != true && CanBeAcceptedBy(Feedback, UserID))
            {
                menu.Add(new ContentMenuItem
                {
                    Label = "採納意見",
                    Icon = "fa-circle-check",
                    PostUrl = Url.Page("./Details", "accept", new { id = Feedback.ArticleID }),
                });
            }

            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Feedback.ArticleID }), Feedback.ArticleID, Feedback.Block));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Feedback, ArticleOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Feedback.ArticleID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            CommentCount = await Context.Comments.CountAsync(c => c.ArticleID == Feedback.ArticleID, cancellationToken),
            ShareType = "Article",
            ShareId = Feedback.ArticleID,
            ShareUrl = Url.Page("./Details", new { id = Feedback.ArticleID }),
            MenuItems = menu,
        };

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, bool block, CancellationToken cancellationToken = default)
    {
        var feedback = await Context.Articles.FirstOrDefaultAsync(
                                                  m => m.ArticleID == id && m.Type == ArticleType.Feedback && !m.IsDeleted, cancellationToken);

        if (feedback == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(User, feedback,
                                    ArticleOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }
        // feedback 已被追蹤，SaveChanges 只會寫入 Block；呼叫 Update 會整列寫回，蓋掉期間累積的 In 幣
        feedback.Block = block;
        await Context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Index");
    }

    /// <summary>
    /// 採納意見回饋，並替回饋者檢查成就。自己發的意見要由其他管理者採納
    /// </summary>
    /// <param name="id">意見回饋的 ArticleID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAcceptAsync(int id, CancellationToken cancellationToken)
    {
        var feedback = await Context.Articles
            .FirstOrDefaultAsync(m => m.ArticleID == id && m.Type == ArticleType.Feedback && !m.IsDeleted, cancellationToken);

        if (feedback == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(User, feedback,
                                    ArticleOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        if (!CanBeAcceptedBy(feedback, UserManager.GetUserId(User)))
        {
            return Forbid();
        }

        bool alreadyAccepted = feedback.Accept == true;
        feedback.Accept = true;

        await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);
        await Context.SaveChangesAsync(cancellationToken);

        // 回報錯誤與採納意見獲得虛擬In幣50枚，同一則回饋只發一次
        if (!alreadyAccepted)
        {
            await coinService.AddVirtualCoinsAsync(
                feedback.ProfileID,
                50,
                new CoinTransactionInfo(
                    CoinTransactionType.FeedbackReward,
                    CoinReferenceType.Article,
                    feedback.ArticleID.ToString(),
                    Note: "意見回饋被採納"), cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);

        // 被採納的是意見的作者，通知透過站內通知送給作者，不顯示在管理員畫面上
        var toasts = await AchievementService.EvaluateAsync(feedback.ProfileID, [AchievementMetric.FeedbacksAccepted], cancellationToken);

        // 採納與獎勵已經提交，通知不因管理員離開頁面而中斷
        await notificationSetter.ForFeedbackAcceptAsync(feedback.ArticleID, feedback.Title, feedback.ProfileID, toasts, CancellationToken.None);

        return RedirectToPage("./Index");
    }

    /// <summary>
    /// 這一筆能不能由指定的管理者採納：要是意見回饋，而且不是管理者自己發的
    /// </summary>
    /// <param name="article">要採納的資料</param>
    /// <param name="managerId">管理者的用戶 ID</param>
    /// <returns>可以採納時為 true</returns>
    private static bool CanBeAcceptedBy(Article article, string managerId) =>
        article.Type == ArticleType.Feedback && article.ProfileID != managerId;
}