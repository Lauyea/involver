using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.Dashboard;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心 B-2 作品表現：每部作品、每篇文章一列，可排序；期間數字讀每日快照
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="userManager">帳號管理</param>
public class WorksModel(ApplicationDbContext context, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 可排序的欄位
    /// </summary>
    public static readonly string[] SortKeys = ["views", "periodViews", "readers", "follows", "likes", "lists", "comments", "coins", "periodCoins", "updated"];

    /// <summary>
    /// 作品表現的一列
    /// </summary>
    public class WorkRow
    {
        /// <summary>內容類型</summary>
        public ContentStatType Type { get; init; }

        /// <summary>作品或文章 ID</summary>
        public int Id { get; init; }

        /// <summary>標題</summary>
        public string Title { get; init; }

        /// <summary>更新時間</summary>
        public DateTime UpdateTime { get; init; }

        /// <summary>總瀏覽</summary>
        public int TotalViews { get; init; }

        /// <summary>期間瀏覽（快照）</summary>
        public int PeriodViews { get; set; }

        /// <summary>不重複讀者（登入的讀者）</summary>
        public int Readers { get; init; }

        /// <summary>追蹤數（只有作品）</summary>
        public int? Follows { get; init; }

        /// <summary>喜歡數（Issue #286）；只有作者在這裡看得到，作品頁不公開</summary>
        public int Likes { get; init; }

        /// <summary>被加入清單的次數（含稍後觀看，不含已刪除的清單）</summary>
        public int Listed { get; init; }

        /// <summary>留言數（作品含章節留言）</summary>
        public int Comments { get; init; }

        /// <summary>累計收到的 In 幣</summary>
        public decimal Coins { get; init; }

        /// <summary>期間收到的 In 幣（快照）</summary>
        public decimal PeriodCoins { get; set; }
    }

    /// <summary>
    /// 排序欄位
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Sort { get; set; } = "views";

    /// <summary>
    /// 作品與文章
    /// </summary>
    public List<WorkRow> Works { get; private set; } = [];

    /// <summary>
    /// 載入作品表現
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var me = UserId;
        if (!SortKeys.Contains(Sort))
        {
            Sort = "views";
        }

        var novels = await context.Novels
            .Where(n => n.ProfileID == me && !n.IsDeleted)
            .Select(n => new WorkRow
            {
                Type = ContentStatType.Novel,
                Id = n.NovelID,
                Title = n.Title,
                UpdateTime = n.UpdateTime,
                TotalViews = n.TotalViews,
                Readers = n.NovelViewers!.Count,
                Follows = n.Follows!.Count,
                Likes = context.ContentLikes.Count(l => l.NovelId == n.NovelID),
                Listed = context.ContentListItems.Count(i => i.NovelId == n.NovelID && !i.ContentList!.IsDeleted),
                Comments = n.Comments!.Count + n.Episodes!.SelectMany(e => e.Comments!).Count(),
                Coins = n.TotalCoins,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var articles = await context.Articles
            .Where(a => a.ProfileID == me && !a.IsDeleted && a.Type == ArticleType.General)
            .Select(a => new WorkRow
            {
                Type = ContentStatType.Article,
                Id = a.ArticleID,
                Title = a.Title,
                UpdateTime = a.UpdateTime,
                TotalViews = a.TotalViews,
                Readers = a.ArticleViewers!.Count,
                Follows = null,
                Likes = context.ContentLikes.Count(l => l.ArticleId == a.ArticleID),
                Listed = context.ContentListItems.Count(i => i.ArticleId == a.ArticleID && !i.ContentList!.IsDeleted),
                Comments = a.Comments!.Count,
                Coins = a.TotalCoins,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        Works = [.. novels, .. articles];

        // 期間數字：快照只記錄有活動的日子，在記憶體加總（decimal）
        var since = DateOnly.FromDateTime(DateTime.Now).AddDays(-Days);
        var stats = await context.DailyContentStats
            .Where(s => s.OwnerProfileId == me && s.Date >= since)
            .Select(s => new { s.ContentType, s.ContentId, s.Views, s.CoinsReceived })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var byContent = stats
            .GroupBy(s => (s.ContentType, s.ContentId))
            .ToDictionary(g => g.Key, g => (Views: g.Sum(s => s.Views), Coins: g.Sum(s => s.CoinsReceived)));

        foreach (var work in Works)
        {
            if (byContent.TryGetValue((work.Type, work.Id), out var period))
            {
                work.PeriodViews = period.Views;
                work.PeriodCoins = period.Coins;
            }
        }

        Works = Sort switch
        {
            "periodViews" => Works.OrderByDescending(w => w.PeriodViews).ToList(),
            "readers" => Works.OrderByDescending(w => w.Readers).ToList(),
            "follows" => Works.OrderByDescending(w => w.Follows ?? -1).ToList(),
            "likes" => Works.OrderByDescending(w => w.Likes).ToList(),
            "lists" => Works.OrderByDescending(w => w.Listed).ToList(),
            "comments" => Works.OrderByDescending(w => w.Comments).ToList(),
            "coins" => Works.OrderByDescending(w => w.Coins).ToList(),
            "periodCoins" => Works.OrderByDescending(w => w.PeriodCoins).ToList(),
            "updated" => Works.OrderByDescending(w => w.UpdateTime).ToList(),
            _ => Works.OrderByDescending(w => w.TotalViews).ToList(),
        };
    }
}
