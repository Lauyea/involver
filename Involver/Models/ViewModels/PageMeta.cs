#nullable enable

namespace Involver.Models.ViewModels;

/// <summary>
/// 頁面的分享與搜尋資訊（Issue #297）：Layout 依這些值輸出 Open Graph、Twitter Card、description、canonical 與 robots。
/// PageModel 實作 <see cref="IHasPageMeta"/> 提供；沒有提供的欄位由 <see cref="Helpers.PageMetaBuilder"/> 補上網站預設值。
/// </summary>
public class PageMeta
{
    /// <summary>
    /// 分享卡片的標題；null 時用頁面的標題（<c>ViewData["Title"]</c>）
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// 描述（純文字，不可以含 HTML）；null 或空白時用網站預設的描述
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// 分享圖片的網址，可以是站內路徑或完整網址；null 或不是 http(s) 時用網站預設圖
    /// </summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Open Graph 的類型，例如 <c>website</c>、<c>article</c>、<c>book</c>；null 時是 <c>website</c>
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// robots meta 的內容，例如 <c>noindex, nofollow</c>；null 時依路徑判斷（見 <see cref="Helpers.PageMetaBuilder.IsPrivatePath"/>）
    /// </summary>
    public string? Robots { get; init; }

    /// <summary>
    /// canonical 的站內路徑（含查詢字串），例如 <c>/Episodes/Details?id=5</c>；null 時用目前的網址，去掉追蹤用的參數
    /// </summary>
    public string? CanonicalPath { get; init; }
}
