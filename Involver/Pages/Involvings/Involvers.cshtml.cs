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

namespace Involver.Pages.Involvings;

[AllowAnonymous]
public class InvolversModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public ICollection<Involving> Involvings { get; set; }

    public int NovelID { get; set; }

    public string TimeSpan { get; set; }

    private async Task LoadAsync(int id, CancellationToken cancellationToken)
    {
        if (TimeSpan == "TotalTime")
        {
            Involvings = await Context.Involvings
            .Include(i => i.Involver)
            .Where(i => i.NovelID == id)
            .OrderByDescending(i => i.TotalValue)
            .Take(100)
            .ToListAsync(cancellationToken);
        }
        else if (TimeSpan == "Monthly")
        {
            Involvings = await Context.Involvings
            .Include(i => i.Involver)
            .Where(i => i.NovelID == id)
            .OrderByDescending(i => i.MonthlyValue)
            .Take(100)
            .ToListAsync(cancellationToken);
        }
        else
        {
            Involvings = await Context.Involvings
            .Include(i => i.Involver)
            .Where(i => i.NovelID == id)
            .OrderByDescending(i => i.LastTime)
            .Take(100)
            .ToListAsync(cancellationToken);
        }
    }

    public async Task<IActionResult> OnGetAsync(int id, string timeSpan, CancellationToken cancellationToken = default)
    {
        NovelID = id;
        TimeSpan = timeSpan;
        if (!await Context.Novels.WhereReadable(User.ToContentViewer(UserManager.GetUserId(User))).AnyAsync(n => n.NovelID == id, cancellationToken))
        {
            return NotFound();
        }

        await LoadAsync(id, cancellationToken);
        if (Involvings.Count != 0)
        {
            return Page();
        }
        else
        {
            return Content("尚無Involving，請點回上一頁");
        }
    }
}