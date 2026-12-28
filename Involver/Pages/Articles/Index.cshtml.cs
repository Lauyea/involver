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
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Pages.Articles;

[AllowAnonymous]
public class IndexModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICategoryService categoryService,
ISeriesService seriesService,
IMemoryCache cache) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 分類篩選的選項
    /// </summary>
    public IReadOnlyList<CategoryOption> Categories { get; private set; } = [];

    /// <summary>
    /// 目前的分類篩選（分類標籤 ID）
    /// </summary>
    public string CurrentType { get; set; }

    /// <summary>
    /// 本頁的文章與分頁資訊（總數、總頁數）
    /// </summary>
    public PaginatedList<ArticleListRow> Articles { get; private set; }

    /// <summary>
    /// 做預覽時從內文開頭取多少字。預覽只顯示 <see cref="Parameters.ContentLength"/> 個字，
    /// 但內文開頭可能是很長的標籤（例如圖片），所以多取一些再去掉標籤
    /// </summary>
    public const int PreviewSourceLength = 2000;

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
        searchString = searchString.TruncateTo(Parameters.SearchStringMaxLength);
        CurrentFilter = searchString;
        CurrentType = searchType;

        var articles = Context.Articles
            .Where(a => a.Type == ArticleType.General);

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
        int? categoryFilter = null;
        if (int.TryParse(searchType, out var categoryId) && Categories.Any(c => c.TagId == categoryId))
        {
            articles = articles.Where(a => a.Tags.Any(t => t.TagId == categoryId));
            categoryFilter = categoryId;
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

        // 總數短暫快取；有搜尋或一般會員（看得到自己被封鎖的文章）時每次重算
        var countKey = ListCountCache.BuildKey("articles", searchString, categoryFilter, isAuthorized, currentUserId);
        var count = await ListCountCache.GetOrCountAsync(cache, countKey, articles, cancellationToken);

        // 只取列表要顯示的欄位：不讀整篇內文，只取開頭一段來做預覽；留言數在資料庫端計算
        var rows = articles
            .Select(a => new ArticleListRow
            {
                Id = a.ArticleID,
                Title = a.Title,
                ImageUrl = a.ImageUrl,
                AuthorId = a.ProfileID,
                AuthorName = a.Profile.UserName,
                Tags = a.Tags.ToList(),
                UpdateTime = a.UpdateTime,
                Views = a.TotalViews,
                CommentCount = a.Comments.Count(),
                ContentHead = a.Content.Substring(0, PreviewSourceLength),
                Blocked = a.Block,
            })
            .AsNoTracking();

        Articles = await PaginatedList<ArticleListRow>.CreateAsync(
            rows, count, PageIndex ?? 1, Parameters.ArticlePageSize, cancellationToken);

        SequelPositions = await seriesService.GetChainPositionsAsync(
            DataAccess.Models.Recommendation.RecommendationContentType.Article,
            Articles.Select(a => a.Id),
            cancellationToken);

        _previews = await BuildPreviewsAsync(cancellationToken);

        BuildListView();
    }

    /// <summary>
    /// 本頁各文章的純文字預覽（文章 ID → 預覽）
    /// </summary>
    private Dictionary<int, string> _previews = [];

    /// <summary>
    /// 用內文開頭一段產生預覽。開頭一段幾乎都是標籤、湊不滿預覽字數時（很少見），只為這幾篇再讀一次整篇內文
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>文章 ID → 預覽</returns>
    private async Task<Dictionary<int, string>> BuildPreviewsAsync(CancellationToken cancellationToken)
    {
        var previews = Articles.ToDictionary(
            a => a.Id,
            a => a.ContentHead.ToPlainTextPreview(Parameters.ContentLength));

        var needFullContent = Articles
            .Where(a => a.ContentHead?.Length == PreviewSourceLength
                && previews[a.Id].Length < Parameters.ContentLength)
            .Select(a => a.Id)
            .ToList();
        if (needFullContent.Count == 0)
        {
            return previews;
        }

        var contents = await Context.Articles
            .Where(a => needFullContent.Contains(a.ArticleID))
            .Select(a => new { a.ArticleID, a.Content })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        foreach (var item in contents)
        {
            previews[item.ArticleID] = item.Content.ToPlainTextPreview(Parameters.ContentLength);
        }

        return previews;
    }

    /// <summary>
    /// 建立列表項目、分類與排序 chip、分頁
    /// </summary>
    private void BuildListView()
    {
        Items = Articles.Select(a => new WorkListItemViewModel
        {
            ContentType = DataAccess.Models.Recommendation.RecommendationContentType.Article,
            Id = a.Id,
            Title = a.Title,
            ImageUrl = a.ImageUrl,
            AuthorId = a.AuthorId,
            AuthorName = a.AuthorName,
            Tags = a.Tags,
            UpdateTime = a.UpdateTime,
            Views = a.Views,
            CommentCount = a.CommentCount,
            Preview = _previews.GetValueOrDefault(a.Id),
            SequelLabel = SequelPositions.TryGetValue(a.Id, out var position) ? $"第 {position} 篇" : null,
            Blocked = a.Blocked,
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