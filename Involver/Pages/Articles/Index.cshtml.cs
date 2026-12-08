using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Articles;

[AllowAnonymous]
public class IndexModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICategoryService categoryService,
ISeriesService seriesService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 分類篩選的選項
    /// </summary>
    public IReadOnlyList<CategoryOption> Categories { get; private set; } = [];

    /// <summary>
    /// 目前的分類篩選（分類標籤 ID）
    /// </summary>
    public string CurrentType { get; set; }

    public PaginatedList<Article> Articles { get; set; }

    /// <summary>
    /// 目前的搜尋文字
    /// </summary>
    public string CurrentFilter { get; set; }

    /// <summary>
    /// 目前的排序
    /// </summary>
    public string CurrentSort { get; set; }

    /// <summary>
    /// 記住「列表／卡片」版面的 cookie 名稱（work-list.js 寫入）
    /// </summary>
    public const string ViewCookie = "articleListView";

    /// <summary>
    /// 版面：list 或 grid（預設卡片）
    /// </summary>
    public string ViewMode { get; private set; } = "grid";

    /// <summary>
    /// 本頁的文章（_WorkListItemPartial）
    /// </summary>
    public List<WorkListItemViewModel> Items { get; private set; } = [];

    /// <summary>
    /// 分類 chip
    /// </summary>
    public FilterChipGroupViewModel CategoryChips { get; private set; }

    /// <summary>
    /// 排序 chip
    /// </summary>
    public FilterChipGroupViewModel SortChips { get; private set; }

    /// <summary>
    /// 分頁
    /// </summary>
    public PaginationViewModel Pagination { get; private set; }

    /// <summary>
    /// 目前選中的分類名稱；沒有分類篩選時為 null
    /// </summary>
    public string CurrentCategoryName { get; private set; }

    /// <summary>
    /// 是否有搜尋或分類篩選
    /// </summary>
    public bool HasFilter => !string.IsNullOrEmpty(CurrentFilter) || !string.IsNullOrEmpty(CurrentType);

    /// <summary>
    /// 本頁各文章的留言數（ArticleID → 留言數）
    /// </summary>
    public Dictionary<int, int> CommentCounts { get; set; } = [];

    /// <summary>
    /// 本頁各文章的純文字預覽（ArticleID → 預覽文字），已去除 HTML 標籤並截斷
    /// </summary>
    public Dictionary<int, string> Previews { get; set; } = [];

    /// <summary>
    /// 續作串的位置（Issue #241）：作品 ID → 第幾篇；不在續作串裡的作品沒有值
    /// </summary>
    public Dictionary<int, int> SequelPositions { get; private set; } = [];

    public async Task OnGetAsync(
        string currentType,
        string searchType,
        string sortOrder,
        string currentFilter,
        string searchString,
        int? PageIndex,
        CancellationToken cancellationToken)
    {
        CurrentSort = sortOrder;
        ViewMode = Request.Cookies[ViewCookie] == "list" ? "list" : "grid";

        if (searchType != null || searchString != null)
        {
            PageIndex = 1;
        }
        else
        {
            searchString = currentFilter;
            searchType = currentType;
        }
        CurrentFilter = searchString;
        CurrentType = searchType;

        var articles = Context.Articles
            .Include(a => a.Profile)
            .Include(a => a.Tags)
            .Where(a => a.Type == ArticleType.General)
            .AsQueryable();

        if (!String.IsNullOrEmpty(searchString))
        {
            // 標籤搜尋只找正式標籤，比對統一格式後的名稱
            var normalizedSearch = TagNameNormalizer.Normalize(searchString);
            var tagId = await Context.Tags
                .Where(t => t.NormalizedName == normalizedSearch && t.Status == TagStatus.Approved)
                .Select(t => (int?)t.TagId)
                .FirstOrDefaultAsync(cancellationToken);

            articles = articles
                .Where(a => a.Profile.UserName.Contains(searchString)
                || a.Title.Contains(searchString)
                || (tagId != null && a.Tags.Any(t => t.TagId == tagId)));
        }

        // 分類篩選：searchType、currentType 是分類標籤 ID
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Article, cancellationToken);
        if (int.TryParse(searchType, out var categoryId) && Categories.Any(c => c.TagId == categoryId))
        {
            articles = articles.Where(a => a.Tags.Any(t => t.TagId == categoryId));
        }
        else
        {
            CurrentType = null;
        }

        switch (sortOrder)
        {
            case "Date":
                articles = articles.OrderBy(s => s.ArticleID);
                break;
            case "View_desc":
                articles = articles.OrderByDescending(s => s.TotalViews);
                break;
            case "View":
                articles = articles.OrderBy(s => s.TotalViews);
                break;
            default:
                articles = articles.OrderByDescending(s => s.ArticleID);
                break;
        }


        var isAuthorized = User.IsInRole(Authorization.Article.Articles.ArticleManagersRole) ||
                       User.IsInRole(Authorization.Article.Articles.ArticleAdministratorsRole);

        var currentUserId = UserManager.GetUserId(User);

        // Only approved contacts are shown UNLESS you're authorized to see them
        // or you are the owner.
        if (!isAuthorized)
        {
            articles = articles.Where(a => a.Block == false
                                        || a.ProfileID == currentUserId);
        }

        // 不顯示軟刪除的資料
        articles = articles.Where(a => a.IsDeleted == false);

        Articles = await PaginatedList<Article>.CreateAsync(
            articles.AsNoTracking(), PageIndex ?? 1, Parameters.ArticlePageSize);

        // 只為了顯示留言數，改在資料庫端計數，不載入整個留言集合
        var articleIds = Articles.Select(a => a.ArticleID).ToList();
        SequelPositions = await seriesService.GetChainPositionsAsync(DataAccess.Models.Recommendation.RecommendationContentType.Article, articleIds, cancellationToken);

        Previews = Articles.ToDictionary(
            a => a.ArticleID,
            a => a.Content.ToPlainTextPreview(Parameters.ContentLength));

        CommentCounts = await Context.Comments
            .Where(c => c.ArticleID != null && articleIds.Contains(c.ArticleID.Value))
            .GroupBy(c => c.ArticleID.Value)
            .Select(g => new { ArticleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ArticleId, x => x.Count, cancellationToken);

        BuildListView();
    }

    /// <summary>
    /// 建立列表項目、分類與排序 chip、分頁
    /// </summary>
    private void BuildListView()
    {
        Items = Articles.Select(a => new WorkListItemViewModel
        {
            ContentType = DataAccess.Models.Recommendation.RecommendationContentType.Article,
            Id = a.ArticleID,
            Title = a.Title,
            ImageUrl = a.ImageUrl,
            AuthorId = a.ProfileID,
            AuthorName = a.Profile?.UserName,
            Tags = a.Tags,
            UpdateTime = a.UpdateTime,
            Views = a.TotalViews,
            CommentCount = CommentCounts.GetValueOrDefault(a.ArticleID),
            Preview = Previews.GetValueOrDefault(a.ArticleID),
            SequelLabel = SequelPositions.TryGetValue(a.ArticleID, out var position) ? $"第 {position} 篇" : null,
            Blocked = a.Block,
        }).ToList();

        CurrentCategoryName = Categories.FirstOrDefault(c => c.TagId.ToString() == CurrentType)?.Name;

        CategoryChips = ListChipHelper.Categories(
            Categories,
            CurrentType,
            type => Url.Page("./Index", new { currentType = type, currentFilter = CurrentFilter, sortOrder = CurrentSort }));

        string SortHref(string sort) => Url.Page("./Index", new { currentType = CurrentType, currentFilter = CurrentFilter, sortOrder = sort });
        SortChips = new FilterChipGroupViewModel
        {
            Label = "排序",
            Chips =
            [
                ListChipHelper.Sort("發布時間", "Date", CurrentSort, true, "由新到舊", "由舊到新", SortHref),
                ListChipHelper.Sort("觀看數", "View", CurrentSort, false, "由多到少", "由少到多", SortHref),
            ],
        };

        Pagination = new PaginationViewModel
        {
            PageIndex = Articles.PageIndex,
            TotalPages = Articles.TotalPages,
            PageName = "/Articles/Index",
            Label = "討論分頁",
            RouteValues = new Dictionary<string, string>
            {
                ["sortOrder"] = CurrentSort,
                ["currentType"] = CurrentType,
                ["currentFilter"] = CurrentFilter,
            },
        };
    }
}