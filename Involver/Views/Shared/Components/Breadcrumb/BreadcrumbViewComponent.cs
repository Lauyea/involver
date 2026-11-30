using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DataAccess.Data;
using Involver.Models.ViewModels;

namespace Involver.Views.Shared.Components.Breadcrumb;

public class BreadcrumbViewComponent(ApplicationDbContext context) : ViewComponent
{
    private const string FeedSegment = "Feed";

    /// <summary>
    /// 和會員首頁共用分頁標籤的動態頁
    /// </summary>
    private static readonly HashSet<string> _feedTabPages = new(StringComparer.OrdinalIgnoreCase)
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
        { "Descriptions", "說明中心" },
        { "Privacy", "隱私權政策" },
        { "Terms", "服務條款" },
        { "Content", "內容政策" },
        { "InCoin", "In 幣說明" },
        { "Voting", "投票說明" },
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
        { "Missions", "任務" },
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
        // 創作者中心
        { "Creator", "創作者中心" },
        { "Works", "作品表現" },
        { "Work", "作品趨勢" },
        { "Readers", "讀者與互動" }
    };

    public async Task<IViewComponentResult> InvokeAsync()
    {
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

        // 動態（/Feed）沒有索引頁。追蹤文章、熱門創作和會員首頁是同一組分頁標籤（_FeedTabsPartial），不顯示麵包屑
        if (path.Length == 2
            && path[0].Equals(FeedSegment, StringComparison.OrdinalIgnoreCase)
            && _feedTabPages.Contains(path[1]))
        {
            return View(new List<BreadcrumbItemViewModel>());
        }

        // Special handling for Identity Profile pages
        if (path.Length > 1 && path[0].Equals("Identity", StringComparison.OrdinalIgnoreCase) && path[1].Equals("Profile", StringComparison.OrdinalIgnoreCase))
        {
            string userId = HttpContext.Request.Query["id"];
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
                && i + 1 < path.Length && path[i+1].Equals("Details", StringComparison.OrdinalIgnoreCase))
            {
                string idFromQuery = HttpContext.Request.Query["id"];
                if (int.TryParse(idFromQuery, out int episodeId))
                {
                    // 只需要標題，不載入章節與小說的全文
                    var episode = await context.Episodes
                        .Where(e => e.EpisodeID == episodeId)
                        .Select(e => new
                        {
                            e.Title,
                            e.NovelID,
                            NovelTitle = e.Novel.Title,
                        })
                        .AsNoTracking()
                        .FirstOrDefaultAsync();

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
                // Case 1: ID in path (e.g., /Novels/Details/10)
                if (segment.Equals("Novels", StringComparison.OrdinalIgnoreCase) && i + 2 < path.Length)
                {
                    var id = path[i + 2];
                    if (int.TryParse(id, out int novelId))
                    {
                        title = await context.Novels
                            .Where(n => n.NovelID == novelId)
                            .Select(n => n.Title)
                            .AsNoTracking()
                            .FirstOrDefaultAsync();
                        if (title != null) i += 2; // Skip action and id
                    }
                }
                // Case 2: ID in query string (e.g., /Articles/Details?id=56)
                else
                {
                    string idFromQuery = HttpContext.Request.Query["id"];
                    if (!string.IsNullOrEmpty(idFromQuery) && segment.Equals("Articles", StringComparison.OrdinalIgnoreCase) && int.TryParse(idFromQuery, out int articleId))
                    {
                        title = await context.Articles
                            .Where(a => a.ArticleID == articleId)
                            .Select(a => a.Title)
                            .AsNoTracking()
                            .FirstOrDefaultAsync();
                        if(title != null) i += 1; // Skip action
                    }
                }

                if (title != null)
                {
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = text, Url = url });
                    breadcrumbs.Add(new BreadcrumbItemViewModel { Text = title, Url = null, IsActive = true });
                    continue;
                }
            }

            breadcrumbs.Add(new BreadcrumbItemViewModel { Text = text, Url = url });
            currentUrl = url;
        }

        if (breadcrumbs.Count != 0 && !breadcrumbs.Last().IsActive)
        {
            breadcrumbs.Last().IsActive = true;
            breadcrumbs.Last().Url = null;
        }

        return View(breadcrumbs);
    }
}
