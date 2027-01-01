using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Extensions;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Feedbacks;

public class CreateModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ILogger<CreateModel> logger) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public IActionResult OnGet()
    {
        return Page();
    }

    [BindProperty]
    public Article Feedback { get; set; }

    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    /// <summary>
    /// 發表意見回饋
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (Feedback.Content?.Length > Parameters.ArticleLength)
        {
            Page();
        }

        ModelState.AddErrorIfTooComplex("Feedback.Content", Feedback.Content);

        if (!ModelState.IsValid)
        {
            // 看 ModelState 錯誤內容
            var errorList = ModelState
                .Where(ms => ms.Value.Errors.Any())
                .Select(ms => new
                {
                    Field = ms.Key,
                    Errors = ms.Value.Errors.Select(e => e.ErrorMessage).ToList()
                }).ToList();

            return Page();
        }

        var user = await UserManager.GetUserAsync(User);

        Feedback.ProfileID = UserManager.GetUserId(User);

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                                    User, Feedback,
                                                    ArticleOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        Article emptyFeedback =
            new Article
            {
                Title = "temp title",
                Content = "temp content",
                ProfileID = Feedback.ProfileID,
                Type = ArticleType.Feedback
            };
        try
        {
            //Protect from overposting attacks
            if (await TryUpdateModelAsync<Article>(
                emptyFeedback,
                "feedback",   // Prefix for form value.
                f => f.Title, f => f.Content))
            {
                emptyFeedback.UpdateTime = DateTime.Now;
                var tempUser = await Context.Profiles.FirstOrDefaultAsync(u => u.ProfileID == Feedback.ProfileID, cancellationToken);
                emptyFeedback.ProfileID = Feedback.ProfileID;
                Context.Articles.Add(emptyFeedback);
                await Context.SaveChangesAsync(cancellationToken);

                // 意見已經存檔，成就失敗只記錄；回報失敗會讓會員重送，多出一則
                List<Toast> toasts = [];
                await Context.TryFollowUpAsync(logger, "Feedback achievements", emptyFeedback.ArticleID,
                    async token => toasts = await AchievementService.EvaluateAsync(Feedback.ProfileID, [AchievementMetric.FeedbacksPosted], token), CancellationToken.None);

                if (toasts.Count > 0)
                {
                    TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
                }

                return RedirectToPage("./Index");
            }
        }
        catch (Exception ex)
        {
            string errormessage = ex.ToString();
        }

        return Page();
    }
}