#nullable enable

namespace Involver.Models.ViewModels;

/// <summary>
/// 提供分享與搜尋資訊的 PageModel（Issue #297）。Layout 的 PageMeta View Component 從頁面的 Model 讀取，不經過 ViewData
/// </summary>
public interface IHasPageMeta
{
    /// <summary>
    /// 這個頁面的分享與搜尋資訊；null 時全部用網站預設值
    /// </summary>
    PageMeta? PageMeta { get; }
}
