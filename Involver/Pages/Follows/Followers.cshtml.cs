using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Follows;

[AllowAnonymous]
public class FollowersModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public int NovelID { get; set; }

    public ICollection<Follow> Follows { get; set; }

    private async Task LoadAsync(int id, CancellationToken cancellationToken)
    {
        Follows = await Context.Follows
            .Include(f => f.Follower)
            .Where(f => f.NovelID == id)
            .OrderByDescending(f => f.UpdateTime)
            .ToListAsync(cancellationToken);
    }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken = default)
    {
        NovelID = id;
        if (!await Context.Novels.WhereReadable(User.ToContentViewer(UserManager.GetUserId(User))).AnyAsync(n => n.NovelID == id, cancellationToken))
        {
            return NotFound();
        }

        await LoadAsync(id, cancellationToken);
        if (Follows != null)
        {
            return Page();
        }
        else
        {
            return NotFound();
        }
    }
}