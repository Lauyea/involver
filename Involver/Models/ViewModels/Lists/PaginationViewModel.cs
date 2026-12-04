namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// 列表頁的分頁（_PaginationPartial）：頁碼連結與跳頁欄位
/// </summary>
public class PaginationViewModel
{
    /// <summary>
    /// 目前頁碼（從 1 開始）
    /// </summary>
    public int PageIndex { get; init; }

    /// <summary>
    /// 總頁數
    /// </summary>
    public int TotalPages { get; init; }

    /// <summary>
    /// 分頁連結指向的頁面，例如 "/Novels/Index"
    /// </summary>
    public string PageName { get; init; } = "./Index";

    /// <summary>
    /// 換頁時要保留的查詢參數（搜尋、分類、排序等）；值為空的參數不會輸出
    /// </summary>
    public IReadOnlyDictionary<string, string> RouteValues { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// 分頁導覽的無障礙名稱
    /// </summary>
    public string Label { get; init; } = "分頁";
}
