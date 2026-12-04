using Involver.Models.ViewModels.Lists;
using Involver.Services;

namespace Involver.Helpers;

/// <summary>
/// 列表頁（/Novels、/Articles）的分類與排序 chip
/// </summary>
public static class ListChipHelper
{
    /// <summary>
    /// 分類 chip：第一個是「全部」，之後依分類順序排列
    /// </summary>
    /// <param name="categories">分類選項</param>
    /// <param name="currentType">目前的分類篩選（分類標籤 ID）；沒有篩選時為 null</param>
    /// <param name="hrefForType">分類標籤 ID（null 為全部）對應的網址</param>
    /// <returns>分類 chip 群組</returns>
    public static FilterChipGroupViewModel Categories(
        IReadOnlyList<CategoryOption> categories,
        string currentType,
        Func<string, string> hrefForType)
    {
        var chips = new List<FilterChipViewModel>
        {
            new() { Label = "全部", Href = hrefForType(null), Selected = string.IsNullOrEmpty(currentType) },
        };

        chips.AddRange(categories.Select(c => new FilterChipViewModel
        {
            Label = c.Name,
            Href = hrefForType(c.TagId.ToString()),
            Icon = c.Icon,
            Selected = currentType == c.TagId.ToString(),
        }));

        return new FilterChipGroupViewModel { Label = "分類", Chips = chips, Scrollable = true };
    }

    /// <summary>
    /// 排序 chip。選中的 chip 再按一次會反轉方向；沒有選中時第一次按是由多到少（由新到舊）
    /// </summary>
    /// <param name="label">顯示文字，例如「觀看數」</param>
    /// <param name="key">排序鍵，例如 "View"；由多到少是 "View_desc"</param>
    /// <param name="currentSort">目前的排序；沒有指定時為 null</param>
    /// <param name="isDefault">沒有指定排序時是否就是這個排序（由多到少）</param>
    /// <param name="descendingText">由多到少的說明，例如「由多到少」</param>
    /// <param name="ascendingText">由少到多的說明，例如「由少到多」</param>
    /// <param name="hrefForSort">排序值對應的網址</param>
    /// <returns>排序 chip</returns>
    public static FilterChipViewModel Sort(
        string label,
        string key,
        string currentSort,
        bool isDefault,
        string descendingText,
        string ascendingText,
        Func<string, string> hrefForSort)
    {
        var descendingKey = $"{key}_desc";
        var selected = currentSort == key || currentSort == descendingKey || (string.IsNullOrEmpty(currentSort) && isDefault);
        var descending = currentSort != key;

        return new FilterChipViewModel
        {
            Label = label,
            Href = hrefForSort(selected && descending ? key : descendingKey),
            Selected = selected,
            Descending = selected ? descending : null,
            Description = selected
                ? $"依{label}排序，目前{(descending ? descendingText : ascendingText)}；再按一次改成{(descending ? ascendingText : descendingText)}"
                : $"依{label}排序（{descendingText}）",
        };
    }
}
