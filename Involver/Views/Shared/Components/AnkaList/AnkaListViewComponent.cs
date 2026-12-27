using DataAccess.Data;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.AnkaList;

/// <summary>
/// 章節裡的安價與投票列表（Issue #420、#426）：放在正文之後，列出這一章的安價與投票、剩餘時間與自己參加過了沒有。
/// 內容由 anka-list.js 從 API 取得；沒有安價與評論投票的章節不顯示，也不呼叫 API。
/// 只有章節投票時也不顯示：投票區就在列表的位置下面，不必再列一次
/// </summary>
/// <param name="context">資料庫</param>
public class AnkaListViewComponent(ApplicationDbContext context) : ViewComponent
{
    /// <summary>
    /// 產生安價與投票列表
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    public async Task<IViewComponentResult> InvokeAsync(int episodeId)
    {
        var hasRounds = await context.Comments
            .AnyAsync(c => c.EpisodeID == episodeId && (c.AnkaDeadline != null || c.Voting != null) && !c.Block, HttpContext.RequestAborted);

        return View(new AnkaListViewModel(episodeId, hasRounds));
    }
}

/// <summary>
/// 安價與投票列表的 ViewModel
/// </summary>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="HasRounds">這一章現在有沒有安價或評論投票，有的話載入頁面時才呼叫 API</param>
public sealed record AnkaListViewModel(int EpisodeId, bool HasRounds);
