using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;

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
public class InvolversModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public class InvolverViewModel
    {
        public string ProfileID { get; set; }
        public string UserName { get; set; }
        public string ImageUrl { get; set; }
        public decimal RecentValue { get; set; }
        public decimal MonthlyValue { get; set; }
        public decimal TotalValue { get; set; }
        public DateTime LastTime { get; set; }
    }

    public class InvolverPageViewModel
    {
        public List<InvolverViewModel> Involvers { get; set; }
        public string TimeSpan { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public InvolverPageViewModel PageViewModel { get; set; }

    /// <summary>
    /// 取得一頁Involve 這位創作者的人
    /// </summary>
    /// <param name="id">會員 ID</param>
    /// <param name="timeSpan">排序的期間</param>
    /// <param name="page">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁紀錄</returns>
    private async Task<List<InvolverViewModel>> GetInvolversAsync(string id, string timeSpan, int page, CancellationToken cancellationToken)
    {
        IQueryable<Involving> query = Context.Involvings
            .Include(i => i.Involver)
            .Where(i => i.ProfileID == id);

        if (timeSpan == "TotalTime")
        {
            query = query.OrderByDescending(i => i.TotalValue);
        }
        else if (timeSpan == "Monthly")
        {
            query = query.OrderByDescending(i => i.MonthlyValue);
        }
        else
        {
            query = query.OrderByDescending(i => i.LastTime);
        }

        var involvers = await query
            .Skip((page - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var involverViewModels = new List<InvolverViewModel>();
        foreach (var involving in involvers)
        {
            if (involving.Involver == null) continue;

            var vm = new InvolverViewModel
            {
                ProfileID = involving.InvolverID,
                UserName = involving.Involver.UserName,
                RecentValue = involving.Value,
                MonthlyValue = involving.MonthlyValue,
                TotalValue = involving.TotalValue,
                LastTime = involving.LastTime,
                ImageUrl = ImagePlaceholder.AvatarOrDefault(involving.Involver.ImageUrl, involving.InvolverID)
            };

            involverViewModels.Add(vm);
        }

        return involverViewModels;
    }

    public async Task<IActionResult> OnGetAsync(string id, string timeSpan, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);
        if (Profile == null)
        {
            return NotFound();
        }

        var involvers = await GetInvolversAsync(id, timeSpan, page: 1, cancellationToken);
        PageViewModel = new InvolverPageViewModel
        {
            Involvers = involvers,
            TimeSpan = timeSpan
        };

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, string timeSpan, int pageIndex, CancellationToken cancellationToken = default)
    {
        var involvers = await GetInvolversAsync(id, timeSpan, pageIndex, cancellationToken);
        var pageViewModel = new InvolverPageViewModel
        {
            Involvers = involvers,
            TimeSpan = timeSpan
        };
        return Partial("_InvolverListPartial", pageViewModel);
    }
}
