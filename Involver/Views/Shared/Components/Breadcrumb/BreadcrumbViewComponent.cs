using System.Security.Claims;

using DataAccess.Data;
using DataAccess.Services;

using Involver.Extensions;
using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.Breadcrumb;

/// <summary>
/// 依目前網址產生麵包屑
/// </summary>
/// <param name="context">資料庫</param>
/// <param name="endpointDataSource">端點清單，用來判斷中間層的網址是不是真的有頁面</param>
public class BreadcrumbViewComponent(ApplicationDbContext context, EndpointDataSource endpointDataSource) : ViewComponent
{
    private const string FeedSegment = "Feed";

    /// <summary>
    /// 和會員首頁共用分頁標籤的動態頁
    /// </summary>
    private static readonly HashSet<string> FeedTabPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "FollowArticles",
        "TrendingCreations",
    };

    private readonly Dictionary<string, string> _pathTranslations = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Novels", "創作" },
        { "Articles", "討論" },
        { "Episodes", "章節" },
        { "Announcements", "公告" },
        { "Feedbacks", "回報與意見" },
        { "Functions", "工具" },
        { "CreateCover", "製作小說封面" },
        { "BracketBuilder", "賽程表產生器" },
        { "TextFormatter", "排版整理與字數統計" },
        { "JudgeHelper", "判定助手" },
        { "Timeline", "時間軸檢視器" },
        { "Descriptions", "說明中心" },
        { "Privacy", "隱私權政策" },
        { "Terms", "服務條款" },
        { "Content", "內容政策" },
        { "InCoin", "In 幣說明" },
        { "Voting", "投票說明" },
        { "Error", "發生錯誤" },
        { "Index", "列表" },
        { "Create", "新增" },
        { "Edit", "編輯" },
        { "Details", "詳細" },
        { "Feed", "動態" },
        { "FollowArticles", "追蹤文章" },
        { "TrendingCreations", "熱門創作" },
        { "Identity", "身分" },
        { "Profile", "個人資料" },
        { "Creations", "創作" },
        { "Interaction", "互動" },
        { "Achievements", "成就" },
        { "Vieweds", "閱讀紀錄" },
        { "Bookshelf", "我的書房" },
        { "Follow", "追蹤" },
        { "Messages", "留言" },
        { "Agrees", "贊同" },
        { "Notifications", "通知" },
        { "FollowCreators", "創作者" },
        { "Followers", "追蹤者" },
        { "ViewedArticles", "文章" },
        { "Involving", "Involving" },
        { "Involvers", "Involvers" },
        { "Account", "帳號" },
        { "Manage", "管理" },
        { "Email", "Email" },
        { "ChangePassword", "變更密碼" },
        { "ExternalLogins", "外部登入" },
        { "PersonalData", "個人資料" },
        { "Wallet", "錢包與會員" },
        { "EditProfile", "個人檔案" },
        { "SetPassword", "設定密碼" },
        { "DeletePersonalData", "刪除帳號" },
        // 管理員後台
        { "Admin", "管理後台" },
        { "Users", "用戶管理" },
        { "People", "任命管理" },
        { "AuditLog", "活動紀錄" },
        { "Suspicious", "可疑帳號" },
        { "Finance", "金流總覽" },
        { "Payments", "訂單" },
        { "Payouts", "分潤清單" },
        { "ContentStats", "內容統計" },
        { "Tags", "標籤" },
        { "Aliases", "合併與別名" },
        { "Categories", "分類" },
        { "Targets", "KPI 目標" },
        { "Recommendations", "推薦設定" },
        { "Events", "重要事件" },
        { "Import", "匯入" },
        { "Revamp", "補發與改版工具" },
        // 創作者中心
        { "Creator", "創作者中心" },
        { "Income", "收入" },
        { "Works", "作品表現" },
        { "Work", "作品趨勢" },
        { "Readers", "讀者與互動" },
        { "Series", "系列" },
        { "SeriesEdit", "編輯系列" },
        { "SeriesNovel", "作品定位" },
        { "SeriesReaders", "核心讀者" },
        { "Recruitment", "角色募集" },
        { "SeriesCharacterCard", "角色卡格式" },
        { "Citations", "引用支線結果" },
        { "NovelMembers", "作品成員" },
        // 清單（Issue #286）
        { "Lists", "我的清單" },
        { "WatchLater", "稍後觀看" },
        { "Liked", "喜歡的內容" },
        { "ContentLists", "清單" }
    };

    /// <summary>
    /// 清單頁（/Lists/{id}）：擁有者看到「我的清單 / 清單名稱」，其他人只看到清單名稱
    /// </summary>
    private const string ListsSegment = "Lists";

    /// <summary>
    /// 系列頁（/Series/{id}）沒有索引頁
    /// </summary>
    private const string SeriesSegment = "Series";

    /// <summary>
    /// 依網址產生麵包屑
    /// </summary>
    /// <param name="cancellationToken">取消權杖；沒有傳入時使用請求的取消權杖</param>
    /// <returns>麵包屑</returns>
    public async Task<IViewComponentResult> InvokeAsync(CancellationToken cancellationToken = default)
    {
        var token = cancellationToken.CanBeCanceled ? cancellationToken : HttpContext.RequestAborted;
        var breadcrumbs = new List<BreadcrumbItemViewModel>();
        var path = HttpContext.Request.Path.ToString().Trim('/').Split('/');

        breadcrumbs.Add(new BreadcrumbItemViewModel { Text = "首頁", Url = "/" });

        if (path.Length == 1 && string.IsNullOrEmpty(path[0]))
        {
            breadcrumbs.First().IsActive = true;
            breadcrumbs.First().Url = null;
            return View(breadcrumbs);
        }

        string currentUrl = "/";

        // 標題只給看得到內容的人：麵包屑用的是網址的 ID，頁面本身檢查過也不能省略
        var viewer = UserClaimsPrincipal.ToContentViewer(UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier));

        // 系列頁：首頁 / 系列名稱
        if (path.Length == 2
            && path[0].Equals(SeriesSegment, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(path[1], out var seriesPageId))
        {
            var seriesTitle = await context.Series
                .Where(s => s.SeriesId == seriesPageId && !s.IsDeleted)
                .Select(s => s.Title)
                .AsNoTracking()
                .FirstOrDefaultAsync(token);
            if (seriesTitle != null)
            {
                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = $"〈{seriesTitle}〉系列", Url = null, IsActive = true });
                return View(breadcrumbs);
            }
        }

        // 邀請連結（Issue #396）：首頁 / 加入作品，不顯示網址裡的代碼
        if (path.Length == 3
            && path[0].Equals("Novels", StringComparison.OrdinalIgnoreCase)
            && path[1].Equals("Join", StringComparison.OrdinalIgnoreCase))
        {
            breadcrumbs.Add(new BreadcrumbItemViewModel { Text = "加入作品", Url = null, IsActive = true });
            return View(breadcrumbs);
        }

        // 支線的角色募集頁（Issue #340）：首頁 / 創作 / 系列 / 小說名稱 / 角色募集
        if (path.Length == 3
            && path[0].Equals("Novels", StringComparison.OrdinalIgnoreCase)
            && path[1].Equals("Recruitment", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(path[2], out var recruitmentNovelId))
        {
            var novel = await context.Novels
                .WhereReadable(viewer)
                .Where(n => n.NovelID == recruitmentNovelId)
                .Select(n => new { n.Title, n.SeriesId, SeriesTitle = n.Series!.IsDeleted ? null : n.Series.Title })
                .AsNoTracking()
                .FirstOrDefaultAsync(token);
            if (novel != null)
            {
                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = _pathTranslations["Novels"], Url = "/Novels/" });
                if (SeriesCrumb(novel.SeriesId, novel.SeriesTitle) is { } seriesCrumb)
                {
                    breadcrumbs.Add(seriesCrumb);
                }

                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = novel.Title, Url = $"/Novels/Details/{recruitmentNovelId}" });
                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = _pathTranslations["Recruitment"], Url = null, IsActive = true });
                return View(breadcrumbs);
            }
        }

        // 清單頁：私人清單只有擁有者看得到，別人看到的是 404 頁，不顯示名稱
        if (path.Length == 2
            && path[0].Equals(ListsSegment, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(path[1], out var listId))
        {
            var viewerId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
            var list = await context.ContentLists
                .Where(l => l.ContentListId == listId && !l.IsDeleted)
                .Where(l => l.Visibility == DataAccess.Models.ContentListModel.ContentListVisibility.Public || l.ProfileId == viewerId)
                .Select(l => new { l.Title, l.ProfileId })
                .AsNoTracking()
                .FirstOrDefaultAsync(token);
            if (list != null)
            {
                if (list.ProfileId == viewerId)
                {
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = _pathTranslations[ListsSegment], Url = "/Lists" });
                }

                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = list.Title, Url = null, IsActive = true });
                return View(breadcrumbs);
            }
        }

        // 動態（/Feed）沒有索引頁。追蹤文章、熱門創作和會員首頁是同一組分頁標籤（_FeedTabsPartial），不顯示麵包屑
        if (path.Length == 2
            && path[0].Equals(FeedSegment, StringComparison.OrdinalIgnoreCase)
            && FeedTabPages.Contains(path[1]))
        {
            return View(new List<BreadcrumbItemViewModel>());
        }

        // Special handling for Identity Profile pages
        if (path.Length > 1 && path[0].Equals("Identity", StringComparison.OrdinalIgnoreCase) && path[1].Equals("Profile", StringComparison.OrdinalIgnoreCase))
        {
            string userId = HttpContext.Request.Query["id"];
            // 沒有 id 時（例如導覽列的「我的書架」）頁面顯示的是自己的資料
            if (string.IsNullOrEmpty(userId))
            {
                userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
            }

            if (!string.IsNullOrEmpty(userId))
            {
                // Add "個人資料" breadcrumb linking to the user's profile page
                breadcrumbs.Add(new BreadcrumbItemViewModel { Text = _pathTranslations["Profile"], Url = $"/Identity/Profile?id={userId}" });

                // Process remaining segments like "Achievements"
                for (int i = 2; i < path.Length; i++)
                {
                    var segment = path[i];
                    if (_pathTranslations.TryGetValue(segment, out var translatedText))
                    {
                        var segmentUrl = $"/Identity/Profile/{segment}?id={userId}";
                        breadcrumbs.Add(new BreadcrumbItemViewModel { Text = translatedText, Url = segmentUrl });
                    }
                }

                // Set the last breadcrumb as active
                if (breadcrumbs.Count != 0)
                {
                    breadcrumbs.Last().IsActive = true;
                    breadcrumbs.Last().Url = null;
                }

                return View(breadcrumbs);
            }
        }

        // Special handling for Identity Account pages
        if (path.Length > 1 && path[0].Equals("Identity", StringComparison.OrdinalIgnoreCase) && path[1].Equals("Account", StringComparison.OrdinalIgnoreCase))
        {
            // Process remaining segments like "Achievements"
            for (int i = 2; i < path.Length; i++)
            {
                var segment = path[i];
                if (_pathTranslations.TryGetValue(segment, out var translatedText))
                {
                    var segmentUrl = $"/Identity/Account/{segment}";
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = translatedText, Url = segmentUrl });
                }
            }

            // Set the last breadcrumb as active
            if (breadcrumbs.Count != 0)
            {
                breadcrumbs.Last().IsActive = true;
                breadcrumbs.Last().Url = null;
            }

            return View(breadcrumbs);
        }

        for (int i = 0; i < path.Length; i++)
        {
            var segment = path[i];
            if (string.IsNullOrEmpty(segment)) continue;

            // 動態（/Feed）沒有索引頁，連過去會 404，略過這一層（例如通知只顯示「首頁 / 通知」）
            if (segment.Equals(FeedSegment, StringComparison.OrdinalIgnoreCase))
            {
                currentUrl += segment + "/";
                continue;
            }

            // Special handling for Episode pages to show Novel path
            if (segment.Equals("Episodes", StringComparison.OrdinalIgnoreCase)
                && i + 1 < path.Length && path[i + 1].Equals("Details", StringComparison.OrdinalIgnoreCase))
            {
                string idFromQuery = HttpContext.Request.Query["id"];
                if (int.TryParse(idFromQuery, out int episodeId))
                {
                    // 只需要標題，不載入章節與小說的全文
                    var episode = await context.Episodes
                        .WhereReadable(viewer, DateTime.UtcNow)
                        .Where(e => e.EpisodeID == episodeId)
                        .Select(e => new
                        {
                            e.Title,
                            e.NovelID,
                            NovelTitle = e.Novel.Title,
                        })
                        .AsNoTracking()
                        .FirstOrDefaultAsync(token);

                    if (episode != null && episode.NovelTitle != null)
                    {
                        // 1. Add "創作"
                        breadcrumbs.Add(new BreadcrumbItemViewModel { Text = _pathTranslations["Novels"], Url = "/Novels/" });
                        // 2. Add Novel Title (linking to Novel Details)
                        breadcrumbs.Add(new BreadcrumbItemViewModel { Text = episode.NovelTitle, Url = $"/Novels/Details/{episode.NovelID}" });
                        // 3. Add Episode Title (active)
                        breadcrumbs.Add(new BreadcrumbItemViewModel { Text = episode.Title, Url = null, IsActive = true });
                        i += 2; // Skip 'Episodes' and 'Details' segments
                        continue;
                    }
                }
            }

            string text = _pathTranslations.TryGetValue(segment, out var translated) ? translated : segment;
            string url = currentUrl + segment + "/";

            var action = (i + 1 < path.Length) ? path[i + 1] : null;
            bool isDetailsPage = action?.Equals("Details", StringComparison.OrdinalIgnoreCase) ?? false;

            if (isDetailsPage)
            {
                string title = null;
                // 作品屬於系列時，在作品標題前加上系列（Issue #241）
                BreadcrumbItemViewModel seriesCrumb = null;
                // Case 1: ID in path (e.g., /Novels/Details/10)
                if (segment.Equals("Novels", StringComparison.OrdinalIgnoreCase) && i + 2 < path.Length)
                {
                    var id = path[i + 2];
                    if (int.TryParse(id, out int novelId))
                    {
                        var novel = await context.Novels
                            .WhereReadable(viewer)
                            .Where(n => n.NovelID == novelId)
                            .Select(n => new { n.Title, n.SeriesId, SeriesTitle = n.Series!.IsDeleted ? null : n.Series.Title })
                            .AsNoTracking()
                            .FirstOrDefaultAsync(token);
                        title = novel?.Title;
                        seriesCrumb = SeriesCrumb(novel?.SeriesId, novel?.SeriesTitle);
                        if (title != null) i += 2; // Skip action and id
                    }
                }
                // Case 2: ID in query string (e.g., /Articles/Details?id=56)
                else
                {
                    string idFromQuery = HttpContext.Request.Query["id"];
                    if (!string.IsNullOrEmpty(idFromQuery) && segment.Equals("Articles", StringComparison.OrdinalIgnoreCase) && int.TryParse(idFromQuery, out int articleId))
                    {
                        var article = await context.Articles
                            .WhereReadable(viewer)
                            .Where(a => a.ArticleID == articleId)
                            .Select(a => new { a.Title, a.SeriesId, SeriesTitle = a.Series!.IsDeleted ? null : a.Series.Title })
                            .AsNoTracking()
                            .FirstOrDefaultAsync(token);
                        title = article?.Title;
                        seriesCrumb = SeriesCrumb(article?.SeriesId, article?.SeriesTitle);
                        if (title != null) i += 1; // Skip action
                    }
                }

                if (title != null)
                {
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = text, Url = url });
                    if (seriesCrumb != null)
                    {
                        breadcrumbs.Add(seriesCrumb);
                    }
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = title, Url = null, IsActive = true });
                    continue;
                }
            }

            // 中間層（例如 /Novels/Edit/、/Episodes/）不一定有頁面，沒有頁面時只顯示文字，避免連到 404
            breadcrumbs.Add(new BreadcrumbItemViewModel { Text = text, Url = HasPage(url) ? url : null });
            currentUrl = url;
        }

        if (breadcrumbs.Count != 0 && !breadcrumbs.Last().IsActive)
        {
            breadcrumbs.Last().IsActive = true;
            breadcrumbs.Last().Url = null;
        }

        return View(breadcrumbs);
    }

    /// <summary>
    /// 網址是否對應到不需要路由參數的 Razor Page（例如 /Novels/ 有，/Novels/Edit/ 沒有）
    /// </summary>
    /// <param name="url">以 / 開頭與結尾的網址</param>
    /// <returns>有頁面時為 true</returns>
    private bool HasPage(string url)
    {
        var path = url.Trim('/');
        return endpointDataSource.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<PageActionDescriptor>() != null)
            .Select(e => LiteralPath(e.RoutePattern))
            .Any(p => p != null && p.Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 路由樣板不帶參數時的網址
    /// </summary>
    /// <param name="pattern">路由樣板</param>
    /// <returns>例如 Novels/Index；有必填參數時為 null</returns>
    private static string LiteralPath(RoutePattern pattern)
    {
        var segments = new List<string>();
        foreach (var segment in pattern.PathSegments)
        {
            if (segment.Parts.All(p => p is RoutePatternLiteralPart))
            {
                segments.Add(string.Concat(segment.Parts.Cast<RoutePatternLiteralPart>().Select(p => p.Content)));
                continue;
            }

            // 選填參數之後就結束；必填參數代表少了參數連不到
            return segment.Parts.OfType<RoutePatternParameterPart>().All(p => p.IsOptional || p.Default != null)
                ? string.Join('/', segments)
                : null;
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// 作品所屬系列的麵包屑
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="seriesTitle">系列名稱；系列已刪除時為 null</param>
    /// <returns>麵包屑；沒有系列時為 null</returns>
    private static BreadcrumbItemViewModel SeriesCrumb(int? seriesId, string seriesTitle) =>
        seriesId is { } id && seriesTitle != null
            ? new BreadcrumbItemViewModel { Text = $"〈{seriesTitle}〉系列", Url = $"/Series/{id}" }
            : null;
}