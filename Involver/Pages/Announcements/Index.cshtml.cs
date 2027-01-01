using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Services;

using Involver.Authorization.Comment;
using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Announcements;

[AllowAnonymous]
public class IndexModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
IMissionService missionService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 幾天內發布或更新的公告標示為「新」
    /// </summary>
    public const int NewDays = 7;

    /// <summary>
    /// 本頁的公告與分頁資訊
    /// </summary>
    public PaginatedList<PostListRow> Announcements { get; private set; }

    /// <summary>
    /// 目前的搜尋文字
    /// </summary>
    public string CurrentFilter { get; set; }

    /// <summary>
    /// 本頁各公告的評論數（ArticleID → 評論數）
    /// </summary>
    public Dictionary<int, int> CommentCounts { get; private set; } = [];

    /// <summary>
    /// 分頁
    /// </summary>
    public PaginationViewModel Pagination { get; private set; }

    /// <summary>
    /// 目前使用者是否可以建立公告
    /// </summary>
    public bool CanCreate { get; private set; }

    /// <summary>
    /// 公告是否在 <see cref="NewDays"/> 天內發布或更新
    /// </summary>
    /// <param name="announcement">公告</param>
    /// <returns>是新公告時為 true</returns>
    public static bool IsNew(PostListRow announcement) => announcement.UpdateTime > DateTime.Now.AddDays(-NewDays);

    public async Task OnGetAsync(
        string currentFilter,
        string searchString,
        int? pageIndex,
        CancellationToken cancellationToken)
    {
        if (searchString != null)
        {
            pageIndex = 1;
        }
        else
        {
            searchString = currentFilter;
        }
        CurrentFilter = searchString;

        var announcements = Context.Articles
            .WhereReadable(User.ToContentViewer(UserManager.GetUserId(User)))
            .Where(a => a.Type == ArticleType.Announcement)
            .Where(a => a.IsDeleted == false);

        //Announcements = await Context.Announcements
        //    .OrderBy(a => a.UpdateTime)
        //    .ToListAsync();

        if (!String.IsNullOrEmpty(searchString))
        {
            announcements = announcements
                .Where(a => a.Profile.UserName.Contains(searchString) || a.Title.Contains(searchString))
                .OrderByDescending(a => a.UpdateTime);
        }

        announcements = announcements.OrderByDescending(a => a.UpdateTime);

        await CheckMissionViewAnnouncementAsync(cancellationToken);

        // 只取列表要顯示的欄位，不讀整篇內文
        var rows = announcements
            .Select(a => new PostListRow
            {
                ArticleID = a.ArticleID,
                Title = a.Title,
                UpdateTime = a.UpdateTime,
                TotalViews = a.TotalViews,
                Block = a.Block,
            })
            .AsNoTracking();
        Announcements = await PaginatedList<PostListRow>.CreateAsync(
            rows, pageIndex ?? 1, Parameters.ArticlePageSize, cancellationToken);

        var ids = Announcements.Select(a => a.ArticleID).ToList();
        CommentCounts = await Context.Comments
            .Where(c => c.ArticleID != null && ids.Contains(c.ArticleID.Value))
            .GroupBy(c => c.ArticleID.Value)
            .Select(g => new { ArticleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ArticleId, x => x.Count, cancellationToken);

        CanCreate = User.IsInRole(Authorization.Article.Articles.ArticleManagersRole)
            || User.IsInRole(Authorization.Article.Articles.ArticleAdministratorsRole);

        Pagination = new PaginationViewModel
        {
            PageIndex = Announcements.PageIndex,
            TotalPages = Announcements.TotalPages,
            PageName = "/Announcements/Index",
            Label = "公告分頁",
            RouteValues = new Dictionary<string, string> { ["currentFilter"] = CurrentFilter },
        };
    }

    /// <summary>
    /// 登入的會員看公告時，完成每週任務「看公告」
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task CheckMissionViewAnnouncementAsync(CancellationToken cancellationToken)
    {
        //Check mission:ViewAnnouncement
        string userId = UserManager.GetUserId(User);
        if (userId != null)
        {
            // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            if (await missionService.CompleteAsync(userId, MissionType.ViewAnnouncement, cancellationToken))
            {
                StatusMessage = MissionMessages.Completed(MissionType.ViewAnnouncement);
            }
        }
    }
}