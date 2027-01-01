using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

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
public class InvolvingModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public class InvolvingViewModel
    {
        public string Type { get; set; }
        public string Title { get; set; }
        public string ImageUrl { get; set; }

        /// <summary>
        /// 連結的頁面；目前的觀看者看不到這個作品時為 null
        /// </summary>
        public string LinkPage { get; set; }
        public string LinkID { get; set; }

        /// <summary>
        /// 可以取消每月 Involve 的小說；只有自己的紀錄裡、目前不公開而且還有每月 Involve 的小說才有值
        /// </summary>
        public int? CancelNovelId { get; set; }
        public decimal RecentValue { get; set; }
        public decimal MonthlyValue { get; set; }
        public decimal TotalValue { get; set; }
        public DateTime LastTime { get; set; }
    }

    public class InvolvingPageViewModel
    {
        public List<InvolvingViewModel> Involvings { get; set; }
        public string TimeSpan { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public InvolvingPageViewModel PageViewModel { get; set; }

    /// <summary>
    /// 不公開的作品在自己的紀錄裡顯示的文字
    /// </summary>
    private const string HiddenWorkTitle = "（目前不公開）";

    /// <summary>
    /// 取得 Involve 紀錄。別人的紀錄不列出看不到的作品；自己的全部列出，金額才對得起來，但看不到的作品不顯示標題與連結
    /// </summary>
    /// <param name="id">Involver 的 ProfileID</param>
    /// <param name="timeSpan">排序的期間</param>
    /// <param name="page">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁紀錄</returns>
    private async Task<List<InvolvingViewModel>> GetInvolvingsAsync(string id, string timeSpan, int page, CancellationToken cancellationToken)
    {
        var viewer = User.ToContentViewer(UserManager.GetUserId(User));
        IQueryable<Involving> query = Context.Involvings
            .Where(i => i.InvolverID == id);

        if (viewer.ProfileId != id)
        {
            query = query.WhereReadable(viewer);
        }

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

        // 對象只取名稱，不讀作品的內文與簡介
        var involvings = await query
            .Skip((page - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .Select(i => new
            {
                i.InvolvingID,
                i.Value,
                i.MonthlyValue,
                i.TotalValue,
                i.LastTime,
                i.ProfileID,
                ProfileName = i.Profile.UserName,
                ProfileImageUrl = i.Profile.ImageUrl,
                i.NovelID,
                NovelTitle = i.Novel.Title,
                i.ArticleID,
                ArticleTitle = i.Article.Title,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var pageIds = involvings.Select(i => i.InvolvingID).ToList();
        var readableIds = (await Context.Involvings
            .WhereReadable(viewer)
            .Where(i => pageIds.Contains(i.InvolvingID))
            .Select(i => i.InvolvingID)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        // 不公開的小說沒有頁面可以進去，列出取消每月 Involve 的連結。這種紀錄只會出現在自己的列表
        var hiddenNovelIds = involvings
            .Where(i => i.NovelID != null && !readableIds.Contains(i.InvolvingID))
            .Select(i => i.NovelID)
            .ToList();
        var monthlyNovelIds = hiddenNovelIds.Count == 0
            ? []
            : await Context.Follows
                .Where(f => f.FollowerID == id && f.NovelMonthlyInvolver && hiddenNovelIds.Contains(f.NovelID))
                .Select(f => f.NovelID)
                .ToListAsync(cancellationToken);

        var involvingViewModels = new List<InvolvingViewModel>();
        foreach (var involving in involvings)
        {
            var vm = new InvolvingViewModel
            {
                RecentValue = involving.Value,
                MonthlyValue = involving.MonthlyValue,
                TotalValue = involving.TotalValue,
                LastTime = involving.LastTime
            };

            if (involving.ProfileID != null)
            {
                vm.Type = "創作者";
                vm.Title = involving.ProfileName;
                vm.LinkPage = "./Index";
                vm.LinkID = involving.ProfileID;
                vm.ImageUrl = ImagePlaceholder.AvatarOrDefault(involving.ProfileImageUrl, involving.ProfileID);
            }
            else if (involving.NovelID != null)
            {
                vm.Type = "創作";
                vm.Title = involving.NovelTitle;
                vm.LinkPage = "/Novels/Details";
                vm.LinkID = involving.NovelID.ToString();
            }
            else if (involving.ArticleID != null)
            {
                vm.Type = "文章";
                vm.Title = involving.ArticleTitle;
                vm.LinkPage = "/Articles/Details";
                vm.LinkID = involving.ArticleID.ToString();
            }

            if (!readableIds.Contains(involving.InvolvingID))
            {
                vm.Title = HiddenWorkTitle;
                vm.LinkPage = null;
                vm.LinkID = null;
                vm.CancelNovelId = monthlyNovelIds.Contains(involving.NovelID) ? involving.NovelID : null;
            }

            involvingViewModels.Add(vm);
        }

        return involvingViewModels;
    }

    public async Task<IActionResult> OnGetAsync(string id, string timeSpan, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);
        if (Profile == null)
        {
            return NotFound();
        }

        var involvings = await GetInvolvingsAsync(id, timeSpan, page: 1, cancellationToken);
        PageViewModel = new InvolvingPageViewModel
        {
            Involvings = involvings,
            TimeSpan = timeSpan
        };

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, string timeSpan, int pageIndex, CancellationToken cancellationToken = default)
    {
        var involvings = await GetInvolvingsAsync(id, timeSpan, pageIndex, cancellationToken);
        var pageViewModel = new InvolvingPageViewModel
        {
            Involvings = involvings,
            TimeSpan = timeSpan
        };
        return Partial("_InvolvingListPartial", pageViewModel);
    }
}
