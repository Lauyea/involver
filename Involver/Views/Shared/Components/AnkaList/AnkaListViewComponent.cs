using DataAccess.Data;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.AnkaList;

/// <summary>
/// 章節裡的安價列表（Issue #420）：放在正文之後，列出這一章的安價、剩餘時間與自己提過了沒有。
/// 內容由 anka-list.js 從 API 取得；沒有安價的章節不顯示，也不呼叫 API
/// </summary>
/// <param name="context">資料庫</param>
public class AnkaListViewComponent(ApplicationDbContext context) : ViewComponent
{
    /// <summary>
    /// 產生安價列表
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    public async Task<IViewComponentResult> InvokeAsync(int episodeId)
    {
        var hasAnka = await context.Comments
            .AnyAsync(c => c.EpisodeID == episodeId && c.AnkaDeadline != null && !c.Block, HttpContext.RequestAborted);

        return View(new AnkaListViewModel(episodeId, hasAnka));
    }
}

/// <summary>
/// 安價列表的 ViewModel
/// </summary>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="HasAnka">這一章現在有沒有安價，有的話載入頁面時才呼叫 API</param>
public sealed record AnkaListViewModel(int EpisodeId, bool HasAnka);
