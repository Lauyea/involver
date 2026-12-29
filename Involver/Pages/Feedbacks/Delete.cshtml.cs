using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Helpers;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Feedbacks;

[AllowBannedMember("刪除自己的作品：隱私權政策請會員在刪除帳號前自行刪除")]
public class DeleteModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Article Feedback { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken = default)
    {
        if (id == null)
        {
            return NotFound();
        }

        Feedback = await Context.Articles.Include(f => f.Profile).FirstOrDefaultAsync(m => m.ArticleID == id && m.Type == ArticleType.Feedback && !m.IsDeleted, cancellationToken);

        if (Feedback == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Feedback,
                                             ArticleOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        return Page();
    }

    /// <summary>
    /// 刪除意見回饋（軟刪除）
    /// </summary>
    /// <remarks>
    /// 與文章一致改用 IsDeleted。硬刪除會因為留言的按讚、觀看紀錄、Involve 等
    /// NO ACTION 外鍵而失敗，且觀看與贊助紀錄不應連帶消失。
    /// </remarks>
    /// <param name="id">ArticleID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAsync(int? id, CancellationToken cancellationToken = default)
    {
        if (id == null)
        {
            return NotFound();
        }

        Feedback = await Context.Articles.FirstOrDefaultAsync(a => a.ArticleID == id && a.Type == ArticleType.Feedback && !a.IsDeleted, cancellationToken);

        if (Feedback == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Feedback,
                                             ArticleOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        Feedback.IsDeleted = true;
        await Context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Index");
    }
}