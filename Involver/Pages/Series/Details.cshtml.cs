using DataAccess.Models.Recommendation;

using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Series;

/// <summary>
/// 系列頁（Issue #241）：系列名稱、說明、作者，以及依發布時間列出的小說與文章（同一串續作排在一起）
/// </summary>
/// <param name="seriesService">系列服務</param>
[AllowAnonymous]
public class DetailsModel(ISeriesService seriesService) : PageModel
{
    /// <summary>
    /// 系列資料
    /// </summary>
    public SeriesPageData Series { get; private set; }

    /// <summary>
    /// 目前的分頁：小說或文章
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Tab { get; set; }

    /// <summary>
    /// 目前顯示的作品類型
    /// </summary>
    public RecommendationContentType ActiveType { get; private set; }

    /// <summary>
    /// 目前分頁的作品
    /// </summary>
    public IReadOnlyList<SeriesWorkItem> Works =>
        ActiveType == RecommendationContentType.Novel ? Series.Novels : Series.Articles;

    /// <summary>
    /// 小說與文章都有時才顯示分頁
    /// </summary>
    public bool ShowTabs => Series.Novels.Count > 0 && Series.Articles.Count > 0;

    /// <summary>
    /// 顯示系列
    /// </summary>
    /// <param name="id">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；系列不存在或已刪除時 404</returns>
    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        Series = await seriesService.GetSeriesPageAsync(id, cancellationToken: cancellationToken);
        if (Series == null)
        {
            return NotFound();
        }

        // 沒有指定或指定的分頁沒有作品時，先顯示有作品的那一種（小說優先）
        var wantsArticles = string.Equals(Tab, "articles", StringComparison.OrdinalIgnoreCase);
        ActiveType = (wantsArticles && Series.Articles.Count > 0) || Series.Novels.Count == 0
            ? RecommendationContentType.Article
            : RecommendationContentType.Novel;
        return Page();
    }
}
