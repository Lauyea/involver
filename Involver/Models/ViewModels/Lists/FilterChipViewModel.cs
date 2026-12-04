namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// 列表頁的篩選或排序 chip（Material Design 3 的 filter chip），點了就換到 <see cref="Href"/>
/// </summary>
public class FilterChipViewModel
{
    /// <summary>
    /// 顯示文字
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// 連結網址（含要保留的查詢參數）
    /// </summary>
    public required string Href { get; init; }

    /// <summary>
    /// 是否為目前選中的條件
    /// </summary>
    public bool Selected { get; init; }

    /// <summary>
    /// Font Awesome 圖示 class（例如 "fa-dragon"）；沒有時不顯示圖示
    /// </summary>
    public string Icon { get; init; }

    /// <summary>
    /// 排序方向：true 由多到少、false 由少到多；不是排序 chip 或沒有選中時為 null
    /// </summary>
    public bool? Descending { get; init; }

    /// <summary>
    /// 滑鼠移過的說明與無障礙名稱；沒有時用 <see cref="Label"/>
    /// </summary>
    public string Description { get; init; }
}

/// <summary>
/// 一組篩選 chip（_FilterChipsPartial）
/// </summary>
public class FilterChipGroupViewModel
{
    /// <summary>
    /// 這組 chip 的無障礙名稱，例如「分類」、「排序」
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// chip 清單
    /// </summary>
    public IReadOnlyList<FilterChipViewModel> Chips { get; init; } = [];

    /// <summary>
    /// 是否在手機寬度改成單行橫向捲動（分類很多時用）
    /// </summary>
    public bool Scrollable { get; init; }
}
