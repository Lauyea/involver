using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心首頁（寫作分頁）：列出自己的小說，連載中的在前面，每部都能直接新增章節
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="userManager">帳號管理</param>
public class IndexModel(ApplicationDbContext context, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 寫作分頁的一部小說
    /// </summary>
    public class NovelRow
    {
        /// <summary>小說 ID</summary>
        public int NovelId { get; init; }

        /// <summary>標題</summary>
        public string Title { get; init; }

        /// <summary>封面圖片網址；沒有時顯示圖示</summary>
        public string ImageUrl { get; init; }

        /// <summary>是否已完結</summary>
        public bool End { get; init; }

        /// <summary>是否被管理者隱藏</summary>
        public bool Block { get; init; }

        /// <summary>是否為私人房間（只有成員能看，Issue #396）</summary>
        public bool IsPrivate { get; init; }

        /// <summary>小說的更新時間</summary>
        public DateTime UpdateTime { get; init; }

        /// <summary>已發布的章節數</summary>
        public int PublishedCount { get; init; }

        /// <summary>排定中、尚未發布的章節數</summary>
        public int ScheduledCount { get; init; }

        /// <summary>最近一個排定的發布時間（UTC）</summary>
        public DateTime? NextPublishAtUtc { get; init; }

        /// <summary>最新一個已發布章節的 ID</summary>
        public int? LatestEpisodeId { get; init; }

        /// <summary>最新一個已發布章節的標題</summary>
        public string LatestEpisodeTitle { get; init; }

        /// <summary>最近一個排定的發布時間（台灣時間），供畫面顯示</summary>
        public DateTime? NextPublishAtTaiwan => NextPublishAtUtc is { } utc ? EpisodePublishing.UtcToTaiwan(utc) : null;
    }

    /// <summary>
    /// 連載中的小說，最近更新的在前面
    /// </summary>
    public List<NovelRow> Ongoing { get; private set; } = [];

    /// <summary>
    /// 已完結的小說，最近更新的在前面
    /// </summary>
    public List<NovelRow> Completed { get; private set; } = [];

    /// <summary>
    /// 載入自己的小說與章節進度
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var me = UserId;
        var nowUtc = DateTime.UtcNow;

        // 已發布、排定中的條件與 EpisodePublishing.WherePublished 一致（Issue #270）
        var novels = await context.Novels
            .Where(n => n.ProfileID == me && !n.IsDeleted)
            .OrderByDescending(n => n.UpdateTime)
            .Select(n => new NovelRow
            {
                NovelId = n.NovelID,
                Title = n.Title,
                ImageUrl = n.ImageUrl,
                End = n.End,
                Block = n.Block,
                IsPrivate = n.Visibility == NovelVisibility.MembersOnly,
                UpdateTime = n.UpdateTime,
                PublishedCount = n.Episodes!
                    .Count(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc)),
                ScheduledCount = n.Episodes!
                    .Count(e => !e.IsDeleted && e.PublishAt > nowUtc),
                NextPublishAtUtc = n.Episodes!
                    .Where(e => !e.IsDeleted && e.PublishAt > nowUtc)
                    .Min(e => e.PublishAt),
                LatestEpisodeId = n.Episodes!
                    .Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc))
                    .OrderByDescending(e => e.EpisodeID)
                    .Select(e => (int?)e.EpisodeID)
                    .FirstOrDefault(),
                LatestEpisodeTitle = n.Episodes!
                    .Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc))
                    .OrderByDescending(e => e.EpisodeID)
                    .Select(e => e.Title)
                    .FirstOrDefault(),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        Ongoing = novels.Where(n => !n.End).ToList();
        Completed = novels.Where(n => n.End).ToList();
    }
}
