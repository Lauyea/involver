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
public class FollowersModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public class FollowerViewModel
    {
        public string ProfileID { get; set; }
        public string UserName { get; set; }
        public string Introduction { get; set; }
        public string ImageUrl { get; set; }
        public DateTime FollowTime { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public List<FollowerViewModel> Followers { get; set; }

    /// <summary>
    /// 取得一頁追蹤者
    /// </summary>
    /// <param name="id">會員 ID</param>
    /// <param name="page">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁紀錄</returns>
    private async Task<List<FollowerViewModel>> GetFollowersAsync(string id, int page, CancellationToken cancellationToken)
    {
        var follows = await Context.Follows
            .Include(f => f.Follower)
            .Where(f => f.ProfileID == id)
            .OrderByDescending(f => f.UpdateTime)
            .Skip((page - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var followerViewModels = new List<FollowerViewModel>();

        foreach (var follow in follows)
        {
            if (follow.Follower == null) continue;

            string imageUrl = ImagePlaceholder.AvatarOrDefault(follow.Follower.ImageUrl, follow.FollowerID);

            followerViewModels.Add(new FollowerViewModel
            {
                ProfileID = follow.FollowerID,
                UserName = follow.Follower.UserName,
                Introduction = follow.Follower.Introduction,
                ImageUrl = imageUrl,
                FollowTime = follow.UpdateTime
            });
        }

        return followerViewModels;
    }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        Followers = await GetFollowersAsync(id, page: 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        var followers = await GetFollowersAsync(id, pageIndex, cancellationToken);
        return Partial("_FollowerListPartial", followers);
    }
}
