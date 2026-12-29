using System.Text.Json;

using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Authorization.Novel;
using Involver.Common;
using Involver.Helpers;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Episodes;

[AllowBannedMember("刪除自己的作品：隱私權政策請會員在刪除帳號前自行刪除")]
public class DeleteModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ISideStoryService sideStoryService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Episode Episode { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken = default)
    {
        if (id == null)
        {
            return NotFound();
        }

        Episode = await Context.Episodes
            .Include(e => e.Novel).FirstOrDefaultAsync(m => m.EpisodeID == id && !m.IsDeleted && !m.Novel.IsDeleted, cancellationToken);

        if (Episode == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Episode.Novel,
                                             NovelOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        return Page();
    }

    /// <summary>
    /// 刪除章節（軟刪除），並解除掛在這一章的支線
    /// </summary>
    /// <param name="id">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到小說頁</returns>
    public async Task<IActionResult> OnPostAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Episode = await Context.Episodes
            .Include(e => e.Novel).FirstOrDefaultAsync(m => m.EpisodeID == id && !m.IsDeleted && !m.Novel.IsDeleted, cancellationToken);

        if (Episode == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Episode.Novel,
                                             NovelOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        var comments = from c in Context.Comments
                       where c.EpisodeID == id
                       select c;
        var votes = from v in Context.Votes
                    where v.NormalOption.Voting.EpisodeID == id
                    select v;

        if (Episode != null)
        {
            //_context.Votes.RemoveRange(votes);
            //_context.Comments.RemoveRange(comments);
            //_context.Episodes.Remove(Episode);

            Episode.IsDeleted = true;

            await Context.SaveChangesAsync(cancellationToken);

            // 掛在這一章的支線保留文字說明，章節設回 null（Issue #340）
            await sideStoryService.ClearAnchorsForEpisodeAsync(Episode.EpisodeID, cancellationToken);
        }

        //return RedirectToPage("./Index");
        return RedirectToPage("/Novels/Details", "OnGet", new { id = Episode.NovelID });
    }
}