using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Services;

using Involver.Common;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class FollowArticlesModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager, 
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public DataAccess.Models.Profile Profile { get; set; }
    public List<Article> Articles { get; set; }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        var followedProfileIds = await Context.Follows
            .Where(f => f.FollowerID == id && f.ProfileID != null)
            .Select(f => f.ProfileID)
            .ToListAsync(cancellationToken);

        Articles = await Context.Articles
            .Include(a => a.Profile)
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => followedProfileIds.Contains(a.ProfileID) && a.Type == ArticleType.General)
            .OrderByDescending(a => a.UpdateTime)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        var followedProfileIds = await Context.Follows
            .Where(f => f.FollowerID == id && f.ProfileID != null)
            .Select(f => f.ProfileID)
            .ToListAsync(cancellationToken);

        var articles = await Context.Articles
            .Include(a => a.Profile)
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => followedProfileIds.Contains(a.ProfileID) && a.Type == ArticleType.General)
            .OrderByDescending(a => a.UpdateTime)
            .Skip((pageIndex - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return Partial("_FollowArticleListPartial", articles);
    }
}
