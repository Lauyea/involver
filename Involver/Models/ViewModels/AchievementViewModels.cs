using System.Globalization;
using System.Text.RegularExpressions;

using DataAccess.Models.AchievementModel;

namespace Involver.Models.ViewModels;

/// <summary>
/// 個人成就頁的排序方式
/// </summary>
public enum AchievementSort
{
    /// <summary>最近解鎖</summary>
    Recent,

    /// <summary>最稀有</summary>
    Rarest,

    /// <summary>等級高的在前</summary>
    Tier,
}

/// <summary>
/// 一個已解鎖的成就。未解鎖的成就不會產生這個物件，所以不會出現在送到瀏覽器的資料裡
/// </summary>
public partial record UnlockedAchievementItem
{
    /// <summary>
    /// 沒有設定圖示時使用的 Font Awesome 圖示
    /// </summary>
    public const string DefaultIcon = "fa-trophy";

    /// <summary>
    /// 名稱
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 說明
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 分類
    /// </summary>
    public AchievementCategory Category { get; init; }

    /// <summary>
    /// 等級
    /// </summary>
    public AchievementTier Tier { get; init; }

    /// <summary>
    /// Font Awesome 圖示名稱（不含 <c>fa-solid</c>）
    /// </summary>
    public string Icon { get; init; } = DefaultIcon;

    /// <summary>
    /// 是否為隱藏成就（解鎖前不會出現在任何地方）
    /// </summary>
    public bool IsHidden { get; init; }

    /// <summary>
    /// 解鎖時間
    /// </summary>
    public DateTime UnlockedAt { get; init; }

    /// <summary>
    /// 解鎖時實際發放的虛擬 In 幣
    /// </summary>
    public decimal RewardedCoins { get; init; }

    /// <summary>
    /// 擁有這個成就的使用者比例（0～100）
    /// </summary>
    public double RarityPercent { get; init; }

    /// <summary>
    /// 等級的 CSS 修飾名稱（bronze、silver、gold、platinum）
    /// </summary>
    public string TierClass => Tier.ToString().ToLowerInvariant();

    /// <summary>
    /// 稀有度的顯示文字：10% 以下顯示一位小數，太小時顯示「&lt; 0.1%」
    /// </summary>
    public string RarityText => FormatRarity(RarityPercent);

    /// <summary>
    /// 稀有度的顯示文字
    /// </summary>
    /// <param name="percent">擁有比例（0～100）</param>
    /// <returns>例如「0.4%」「12%」</returns>
    public static string FormatRarity(double percent) => percent switch
    {
        < 0.1 => "< 0.1%",
        < 10 => $"{Math.Round(percent, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture)}%",
        _ => $"{Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}%",
    };

    /// <summary>
    /// 只接受單一個 Font Awesome 圖示名稱（例如 fa-feather），其餘一律用預設圖示。
    /// 和 site.js 的 ACHIEVEMENT_ICON_PATTERN 相同，頁面與通知顯示的圖示才會一致
    /// </summary>
    /// <param name="icon">資料庫裡的圖示名稱</param>
    /// <returns>可以直接放進 class 的圖示名稱</returns>
    public static string NormalizeIcon(string icon) =>
        icon is not null && IconPattern().IsMatch(icon) ? icon : DefaultIcon;

    /// <summary>
    /// 單一個 Font Awesome 圖示名稱
    /// </summary>
    [GeneratedRegex("^fa-[a-z0-9-]+$")]
    private static partial Regex IconPattern();
}

/// <summary>
/// 分類 chip：只列出這位使用者有解鎖成就的分類
/// </summary>
/// <param name="Category">分類</param>
/// <param name="Count">這個分類已解鎖的數量</param>
public record AchievementCategoryFilter(AchievementCategory Category, int Count);

/// <summary>
/// 個人成就頁
/// </summary>
public class ProfileAchievementsViewModel
{
    /// <summary>
    /// 目前篩選與排序後要顯示的成就
    /// </summary>
    public IReadOnlyList<UnlockedAchievementItem> Items { get; init; } = [];

    /// <summary>
    /// 已解鎖的總數（不受分類篩選影響）
    /// </summary>
    public int UnlockedCount { get; init; }

    /// <summary>
    /// 累計獲得的虛擬 In 幣
    /// </summary>
    public decimal TotalRewarded { get; init; }

    /// <summary>
    /// 最稀有的幾個成就（頁首顯示）
    /// </summary>
    public IReadOnlyList<UnlockedAchievementItem> Rarest { get; init; } = [];

    /// <summary>
    /// 有解鎖成就的分類
    /// </summary>
    public IReadOnlyList<AchievementCategoryFilter> Categories { get; init; } = [];

    /// <summary>
    /// 目前選的分類；null 為全部
    /// </summary>
    public AchievementCategory? SelectedCategory { get; init; }

    /// <summary>
    /// 目前的排序
    /// </summary>
    public AchievementSort Sort { get; init; }
}

/// <summary>
/// 成就大放送的彙總對話框
/// </summary>
public class AchievementGiveawayViewModel
{
    /// <summary>
    /// 已解鎖的成就數
    /// </summary>
    public int UnlockedCount { get; init; }

    /// <summary>
    /// 累計獲得的虛擬 In 幣
    /// </summary>
    public decimal TotalRewarded { get; init; }

    /// <summary>
    /// 對話框上顯示的成就（等級高的在前）
    /// </summary>
    public IReadOnlyList<UnlockedAchievementItem> Highlights { get; init; } = [];

    /// <summary>
    /// 使用者 ID，連到成就頁
    /// </summary>
    public required string ProfileId { get; init; }
}
