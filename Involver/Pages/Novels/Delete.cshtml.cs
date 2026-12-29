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

namespace Involver.Pages.Novels;

[AllowBannedMember("刪除自己的作品：隱私權政策請會員在刪除帳號前自行刪除")]
public class DeleteModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ISideStoryService sideStoryService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Novel Novel { get; set; }

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken = default)
    {
        if (id == null)
        {
            return NotFound();
        }

        Novel = await Context.Novels
            .Include(n => n.Profile)
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(m => m.NovelID == id && !m.IsDeleted, cancellationToken);

        if (Novel == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Novel,
                                             NovelOperations.Delete);

        return !isAuthorized.Succeeded ? Forbid() : Page();
    }

    /// <summary>
    /// 刪除小說（軟刪除），並解除掛在這部小說章節上的支線
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到小說列表</returns>
    public async Task<IActionResult> OnPostAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Novel = await Context.Novels.FirstOrDefaultAsync(m => m.NovelID == id && !m.IsDeleted, cancellationToken);

        if (Novel == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                             User, Novel,
                                             NovelOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        var comments = from c in Context.Comments
                       where c.NovelID == id
                       select c;

        var episodes = from e in Context.Episodes
                       where e.NovelID == id
                       select e;
        var commentsInEpisodes = from c in Context.Comments
                                 where c.Episode.NovelID == id
                                 select c;
        var votes = from v in Context.Votes
                    where v.NormalOption.Voting.Episode.NovelID == id
                    select v;
        var involvings = from i in Context.Involvings
                         where i.NovelID == id
                         select i;
        var follows = from f in Context.Follows
                      where f.NovelID == id
                      select f;

        if (Novel != null)
        {
            //_context.Follows.RemoveRange(follows);
            //_context.Involvings.RemoveRange(involvings);
            //_context.Votes.RemoveRange(votes);
            //_context.Comments.RemoveRange(comments);
            //_context.Comments.RemoveRange(commentsInEpisodes);
            //_context.Episodes.RemoveRange(episodes);
            //_context.Novels.Remove(Novel);

            Novel.IsDeleted = true;

            await Context.SaveChangesAsync(cancellationToken);

            // 掛在這部小說任何一章的支線保留文字說明，章節設回 null（Issue #340）
            await sideStoryService.ClearAnchorsForNovelAsync(Novel.NovelID, cancellationToken);
        }

        return RedirectToPage("./Index");
    }
}