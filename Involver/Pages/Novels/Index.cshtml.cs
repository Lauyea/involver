using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Lists;
using Involver.Services;
using Involver.Services.Recommendations;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Pages.Novels;

[AllowAnonymous]
public class IndexModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICategoryService categoryService,
ISeriesService seriesService,
IRecommendationSettingsService recommendationSettings,
IMemoryCache cache) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 分類篩選的選項
    /// </summary>
    public IReadOnlyList<CategoryOption> Categories { get; private set; } = [];

    /// <summary>
    /// 記住「列表／卡片」版面的 cookie 名稱（work-list.js 寫入）
    /// </summary>
    public const string ViewCookie = "novelListView";

    /// <summary>
    /// 目前的分類篩選（分類標籤 ID）
    /// </summary>
    public string CurrentType { get; set; }

    /// <summary>
    /// 目前的搜尋文字
    /// </summary>
    public string CurrentFilter { get; set; }

    /// <summary>
    /// 目前的排序
    /// </summary>
    public string CurrentSort { get; set; }

    /// <summary>
    /// 本頁的作品與分頁資訊（總數、總頁數）
    /// </summary>
    public PaginatedList<NovelListRow> Novels { get; private set; }

    /// <summary>
    /// 本頁的作品（_WorkListItemPartial）
    /// </summary>
    public List<WorkListItemViewModel> Items { get; private set; } = [];

    /// <summary>
    /// 版面：list 或 grid
    /// </summary>
    public string ViewMode { get; private set; } = "list";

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
    /// 續作串的位置（Issue #241）：作品 ID → 第幾部；不在續作串裡的作品沒有值
    /// </summary>
    public Dictionary<int, int> SequelPositions { get; private set; } = [];

    public async Task OnGetAsync(
        string currentType,
        string searchType,
        string sortOrder,
        string currentFilter,
        string searchString,
        int? pageIndex,
        CancellationToken cancellationToken)
    {
        CurrentSort = sortOrder;
        ViewMode = Request.Cookies[ViewCookie] == "grid" ? "grid" : "list";

        if (searchType != null || searchString != null)
        {
            pageIndex = 1;
        }
        else
        {
            searchString = currentFilter;
            searchType = currentType;
        }
        searchString = searchString.TruncateTo(Parameters.SearchStringMaxLength);
        CurrentFilter = searchString;
        CurrentType = searchType;

        IQueryable<Novel> novels = Context.Novels;

        if (!String.IsNullOrEmpty(searchString))
        {
            // 標籤搜尋只找正式標籤，比對統一格式後的名稱
            var normalizedSearch = TagNameNormalizer.Normalize(searchString);
            var tagId = await Context.Tags
                .Where(t => t.NormalizedName == normalizedSearch && t.Status == TagStatus.Approved)
                .Select(t => (int?)t.TagId)
                .FirstOrDefaultAsync(cancellationToken);

            novels = novels.Where(n => n.Profile.UserName.Contains(searchString)
                                   || n.Title.Contains(searchString)
                                   || (tagId != null && n.Tags.Any(t => t.TagId == tagId)));
        }

        // 分類篩選：searchType、currentType 是分類標籤 ID
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);
        int? categoryFilter = null;
        if (int.TryParse(searchType, out var categoryId) && Categories.Any(c => c.TagId == categoryId))
        {
            novels = novels.Where(n => n.Tags.Any(t => t.TagId == categoryId));
            categoryFilter = categoryId;
        }
        else
        {
            CurrentType = null;
        }

        switch (sortOrder)
        {
            case "Date":
                novels = novels.OrderBy(s => s.UpdateTime);
                break;
            case "Incoin_desc":
            case "Incoin":
                // 依快取的名次排序，不在這個查詢裡加總每部作品的票，見下面的 GetCoinSortedPageAsync
                break;
            case "View_desc":
                novels = novels.OrderByDescending(s => s.TotalViews);
                break;
            case "View":
                novels = novels.OrderBy(s => s.TotalViews);
                break;
            default:
                novels = novels.OrderByDescending(s => s.UpdateTime);
                break;
        }

        var currentUserId = UserManager.GetUserId(User);
        var viewer = User.ToContentViewer(currentUserId);

        // 被封鎖的只有作者與管理者看得到；私人房間只列給作者與成員，沒有加入的管理者也不列（Issue #488）
        novels = novels.WhereListed(viewer);

        // 不顯示軟刪除的資料
        novels = novels.Where(n => n.IsDeleted == false);

        if (sortOrder is "Incoin_desc" or "Incoin")
        {
            Novels = await GetCoinSortedPageAsync(novels, pageIndex ?? 1, descending: sortOrder == "Incoin_desc", cancellationToken);
        }
        else
        {
            // 只有未登入時快取總數。登入的人看得到自己加入的私人房間，每個人的總數不同，管理者也不能共用一份（Issue #488）
            var countKey = ListCountCache.BuildKey("novels", searchString, categoryFilter, canSeeBlocked: false, currentUserId);
            var count = await ListCountCache.GetOrCountAsync(cache, countKey, novels, cancellationToken);
            Novels = await PaginatedList<NovelListRow>.CreateAsync(
                SelectRows(novels), count, pageIndex ?? 1, Parameters.ArticlePageSize, cancellationToken);
        }

        SequelPositions = await seriesService.GetChainPositionsAsync(
            DataAccess.Models.Recommendation.RecommendationContentType.Novel, Novels.Select(n => n.Id), cancellationToken);

        BuildListView();
    }

    /// <summary>
    /// 依 In 幣排序的一頁：先比本月，同分再比總累積，不計目前不可信帳號的虛擬 In 幣票（Issue #327）。
    /// 名次是快取的，看不看得到每次都重新查詢，所以剛被封鎖或刪除的作品不會出現。
    /// 私人房間的 In 幣不列入比較，不論由多到少或由少到多都排在最後（Issue #488）
    /// </summary>
    /// <param name="novels">觀看者看得到、符合搜尋與分類的作品</param>
    /// <param name="pageIndex">頁碼（從 1 開始）；超出範圍時改成最接近的有效頁碼</param>
    /// <param name="descending">由多到少</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這一頁的作品與分頁資訊</returns>
    private async Task<PaginatedList<NovelListRow>> GetCoinSortedPageAsync(
        IQueryable<Novel> novels,
        int pageIndex,
        bool descending,
        CancellationToken cancellationToken)
    {
        var trustDays = (await recommendationSettings.GetActiveAsync(cancellationToken)).Settings.TrustMinAccountAgeDays;
        var ranks = await NovelCoinRanking.GetRanksAsync(Context, cache, trustDays, cancellationToken);
        var candidates = await novels
            .Select(n => new { n.NovelID, IsPrivate = n.Visibility == NovelVisibility.MembersOnly })
            .ToListAsync(cancellationToken);

        pageIndex = Math.Clamp(pageIndex, 1, Math.Max(1, (int)Math.Ceiling(candidates.Count / (double)Parameters.ArticlePageSize)));
        var pageIds = NovelCoinRanking.SortByRank(candidates.Where(n => !n.IsPrivate).Select(n => n.NovelID), ranks, descending)
            .Concat(candidates.Where(n => n.IsPrivate).Select(n => n.NovelID).OrderDescending())
            .Skip((pageIndex - 1) * Parameters.ArticlePageSize)
            .Take(Parameters.ArticlePageSize)
            .ToList();
        var rows = await SelectRows(novels.Where(n => pageIds.Contains(n.NovelID)))
            .ToListAsync(cancellationToken);

        return new PaginatedList<NovelListRow>(
            rows.OrderBy(r => pageIds.IndexOf(r.Id)).ToList(), candidates.Count, pageIndex, Parameters.ArticlePageSize);
    }

    /// <summary>
    /// 只取列表要顯示的欄位，不讀簡介與作者的完整資料
    /// </summary>
    /// <param name="novels">作品查詢</param>
    /// <returns>列表的資料列</returns>
    private static IQueryable<NovelListRow> SelectRows(IQueryable<Novel> novels) =>
        novels
            .Select(n => new NovelListRow
            {
                Id = n.NovelID,
                Title = n.Title,
                ImageUrl = n.ImageUrl,
                AuthorId = n.ProfileID,
                AuthorName = n.Profile.UserName,
                Tags = n.Tags.ToList(),
                UpdateTime = n.UpdateTime,
                Views = n.TotalViews,
                TotalCoins = n.TotalCoins,
                MonthlyCoins = n.MonthlyCoins,
                Ended = n.End,
                Blocked = n.Block,
                IsPrivate = n.Visibility == NovelVisibility.MembersOnly,
            })
            .AsNoTracking();

    /// <summary>
    /// 建立列表項目、分類與排序 chip、分頁
    /// </summary>
    private void BuildListView()
    {
        Items = Novels.Select(n => new WorkListItemViewModel
        {
            ContentType = DataAccess.Models.Recommendation.RecommendationContentType.Novel,
            Id = n.Id,
            Title = n.Title,
            ImageUrl = n.ImageUrl,
            AuthorId = n.AuthorId,
            AuthorName = n.AuthorName,
            Tags = n.Tags,
            UpdateTime = n.UpdateTime,
            Views = n.Views,
            TotalCoins = n.TotalCoins,
            MonthlyCoins = n.MonthlyCoins,
            SequelLabel = SequelPositions.TryGetValue(n.Id, out var position) ? $"第 {position} 部" : null,
            Ended = n.Ended,
            Blocked = n.Blocked,
            IsPrivate = n.IsPrivate,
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
                ListChipHelper.Sort("更新時間", "Date", CurrentSort, true, "由新到舊", "由舊到新", SortHref),
                ListChipHelper.Sort("觀看數", "View", CurrentSort, false, "由多到少", "由少到多", SortHref),
                ListChipHelper.Sort("In 幣", "Incoin", CurrentSort, false, "本月由多到少", "本月由少到多", SortHref),
            ],
        };

        Pagination = new PaginationViewModel
        {
            PageIndex = Novels.PageIndex,
            TotalPages = Novels.TotalPages,
            PageName = "/Novels/Index",
            Label = "創作分頁",
            RouteValues = new Dictionary<string, string>
            {
                ["sortOrder"] = CurrentSort,
                ["currentType"] = CurrentType,
                ["currentFilter"] = CurrentFilter,
            },
        };
    }
}