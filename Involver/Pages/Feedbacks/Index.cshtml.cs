using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;

using Involver.Common;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Feedbacks;

[AllowAnonymous]
public class IndexModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 狀態篩選：待處理
    /// </summary>
    public const string PendingStatus = "pending";

    /// <summary>
    /// 狀態篩選：已採納
    /// </summary>
    public const string AcceptedStatus = "accepted";

    /// <summary>
    /// 目前的搜尋文字（比對標題與作者）
    /// </summary>
    public string CurrentFilter { get; set; }

    /// <summary>
    /// 目前的狀態篩選：<see cref="PendingStatus"/>、<see cref="AcceptedStatus"/> 或 null（全部）
    /// </summary>
    public string CurrentStatus { get; set; }

    public PaginatedList<Article> Feedbacks { get; set; }

    /// <summary>
    /// 本頁各回報的評論數（ArticleID → 評論數）
    /// </summary>
    public Dictionary<int, int> CommentCounts { get; private set; } = [];

    /// <summary>
    /// 狀態 chip
    /// </summary>
    public FilterChipGroupViewModel StatusChips { get; private set; }

    /// <summary>
    /// 分頁
    /// </summary>
    public PaginationViewModel Pagination { get; private set; }

    /// <summary>
    /// 是否有搜尋或狀態篩選
    /// </summary>
    public bool HasFilter => !string.IsNullOrEmpty(CurrentFilter) || CurrentStatus != null;

    public async Task OnGetAsync(
        string currentFilter,
        string searchString,
        string status,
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
        CurrentStatus = status is PendingStatus or AcceptedStatus ? status : null;

        var feedbacks = Context.Articles
                    .Include(f => f.Profile)
                    .Where(f => f.Type == ArticleType.Feedback)
                    .Where(f => f.IsDeleted == false);

        if (!String.IsNullOrEmpty(searchString))
        {
            feedbacks = feedbacks.Where(f => f.Title.Contains(searchString) || f.Profile.UserName.Contains(searchString));
        }

        if (CurrentStatus == AcceptedStatus)
        {
            feedbacks = feedbacks.Where(f => f.Accept == true);
        }
        else if (CurrentStatus == PendingStatus)
        {
            feedbacks = feedbacks.Where(f => f.Accept != true);
        }

        feedbacks = feedbacks.OrderByDescending(f => f.UpdateTime);

        var isAuthorized = User.IsInRole(Authorization.Article.Articles.ArticleManagersRole) ||
                       User.IsInRole(Authorization.Article.Articles.ArticleAdministratorsRole);

        var currentUserId = UserManager.GetUserId(User);

        // Only approved contacts are shown UNLESS you're authorized to see them
        // or you are the owner.
        if (!isAuthorized)
        {
            feedbacks = feedbacks.Where(f => f.Block == false
                                        || f.ProfileID == currentUserId);
        }

        Feedbacks = await PaginatedList<Article>.CreateAsync(
            feedbacks.AsNoTracking(), pageIndex ?? 1, Parameters.ArticlePageSize, cancellationToken);

        var ids = Feedbacks.Select(f => f.ArticleID).ToList();
        CommentCounts = await Context.Comments
            .Where(c => c.ArticleID != null && ids.Contains(c.ArticleID.Value))
            .GroupBy(c => c.ArticleID.Value)
            .Select(g => new { ArticleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ArticleId, x => x.Count, cancellationToken);

        StatusChips = new FilterChipGroupViewModel
        {
            Label = "狀態",
            Chips =
            [
                new() { Label = "全部", Href = Url.Page("./Index", new { currentFilter = CurrentFilter }), Selected = CurrentStatus == null },
                new() { Label = "待處理", Icon = "fa-hourglass-half", Href = Url.Page("./Index", new { currentFilter = CurrentFilter, status = PendingStatus }), Selected = CurrentStatus == PendingStatus },
                new() { Label = "已採納", Icon = "fa-circle-check", Href = Url.Page("./Index", new { currentFilter = CurrentFilter, status = AcceptedStatus }), Selected = CurrentStatus == AcceptedStatus },
            ],
        };

        Pagination = new PaginationViewModel
        {
            PageIndex = Feedbacks.PageIndex,
            TotalPages = Feedbacks.TotalPages,
            PageName = "/Feedbacks/Index",
            Label = "回報與意見分頁",
            RouteValues = new Dictionary<string, string>
            {
                ["currentFilter"] = CurrentFilter,
                ["status"] = CurrentStatus,
            },
        };
    }
}