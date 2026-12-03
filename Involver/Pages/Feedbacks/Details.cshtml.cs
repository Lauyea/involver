using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;
using Involver.Common;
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

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex)
    {
        if (id == null)
        {
            return NotFound();
        }

        Feedback = await Context.Articles
            .Include(f => f.Profile)
            .FirstOrDefaultAsync(f => f.ArticleID == id);

        if (Feedback == null)
        {
            return NotFound();
        }

        //Comments = Context.Comments.Where(c => c.FeedbackID == id).OrderByDescending(c => c.UpdateTime).ToList();

        var isAuthorized = User.IsInRole(Authorization.Article.Articles.ArticleManagersRole) ||
                       User.IsInRole(Authorization.Article.Articles.ArticleAdministratorsRole);

        UserID = UserManager.GetUserId(User);

        if (!isAuthorized
            && UserID != Feedback.ProfileID
            && Feedback.Block)
        {
            return Forbid();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, bool block)
    {
        var feedback = await Context.Articles.FirstOrDefaultAsync(
                                                  m => m.ArticleID == id);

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
        await Context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }

    /// <summary>
    /// 採納意見回饋，並替回饋者檢查成就
    /// </summary>
    /// <param name="id">意見回饋的 ArticleID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAcceptAsync(int id, CancellationToken cancellationToken)
    {
        var feedback = await Context.Articles
            .FirstOrDefaultAsync(m => m.ArticleID == id);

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
        bool alreadyAccepted = feedback.Accept == true;
        feedback.Accept = true;

        await using var transaction = await Context.Database.BeginTransactionAsync();
        await Context.SaveChangesAsync();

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
                    Note: "意見回饋被採納"));
        }
        await transaction.CommitAsync();

        // 被採納的是意見的作者，通知透過站內通知送給作者，不顯示在管理員畫面上
        var toasts = await AchievementService.EvaluateAsync(feedback.ProfileID, [AchievementMetric.FeedbacksAccepted], cancellationToken);

        await notificationSetter.ForFeedbackAcceptAsync(feedback.ArticleID, feedback.Title, feedback.ProfileID, toasts);

        return RedirectToPage("./Index");
    }
}