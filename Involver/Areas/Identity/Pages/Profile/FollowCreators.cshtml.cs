using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class FollowCreatorsModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public class FollowedCreatorViewModel
    {
        public string ProfileID { get; set; }
        public string UserName { get; set; }
        public string Introduction { get; set; }
        public string ImageUrl { get; set; }
        public bool IsMonthlyInvolver { get; set; }
        public DateTime FollowTime { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public List<FollowedCreatorViewModel> Creators { get; set; }

    /// <summary>
    /// 取得一頁追蹤的創作者
    /// </summary>
    /// <param name="id">會員 ID</param>
    /// <param name="page">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁紀錄</returns>
    private async Task<List<FollowedCreatorViewModel>> GetFollowedCreatorsAsync(string id, int page, CancellationToken cancellationToken)
    {
        var follows = await Context.Follows
            .Include(f => f.Profile)
            .Where(f => f.FollowerID == id && f.ProfileID != null)
            .OrderByDescending(f => f.UpdateTime)
            .Skip((page - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var creatorViewModels = new List<FollowedCreatorViewModel>();

        foreach (var follow in follows)
        {
            if (follow.Profile == null) continue;

            string imageUrl = ImagePlaceholder.AvatarOrDefault(follow.Profile.ImageUrl, follow.ProfileID);

            creatorViewModels.Add(new FollowedCreatorViewModel
            {
                ProfileID = follow.ProfileID,
                UserName = follow.Profile.UserName,
                Introduction = follow.Profile.Introduction,
                ImageUrl = imageUrl,
                IsMonthlyInvolver = follow.ProfileMonthlyInvolver,
                FollowTime = follow.UpdateTime
            });
        }

        return creatorViewModels;
    }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        Creators = await GetFollowedCreatorsAsync(id, page: 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        var creators = await GetFollowedCreatorsAsync(id, pageIndex, cancellationToken);
        return Partial("_FollowCreatorListPartial", creators);
    }
}
