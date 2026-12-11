using Involver.Models.ViewModels.Navigation;

namespace Involver.Common;

/// <summary>
/// 網站的導覽項目：頁首、手機底部導覽列、頁尾與工具箱頁都從這裡產生，新增頁面時只要改一個地方
/// </summary>
public static class SiteNavigation
{
    /// <summary>
    /// 主要入口，依顯示順序排列
    /// </summary>
    public static IReadOnlyList<SiteNavItem> PrimaryItems { get; } =
    [
        new("首頁", "/Index", "fa-solid fa-house", ["/", "/Index", "/Feed/FollowArticles", "/Feed/TrendingCreations"]),
        new("創作", "/Novels/Index", "fa-solid fa-book-open", ["/Novels", "/Episodes"]),
        new("討論", "/Articles/Index", "fa-solid fa-comments", ["/Articles"]),
        new("工具", "/Functions/Index", "fa-solid fa-toolbox", ["/Functions"]),
    ];

    /// <summary>
    /// 主要入口中的「工具」，頁首會改成顯示工具選單
    /// </summary>
    public const string ToolsPagePath = "/Functions/Index";

    /// <summary>
    /// 頁首工具選單最多放幾個工具，超過時選單太長，其他工具從「查看全部工具」進入
    /// </summary>
    public const int MaxMenuTools = 4;

    /// <summary>
    /// 免費工具，不用登入就能使用（工具箱頁顯示全部）
    /// </summary>
    public static IReadOnlyList<SiteToolLink> Tools { get; } =
    [
        new("製作小說封面", "為你的小說產生獨一無二的封面。", "/Functions/CreateCover", "fa-solid fa-image", ShowInMenu: true),
        new("Markdown 轉換器", "把 Markdown 轉成 HTML，並即時預覽。", "/Functions/MarkdownToHtml", "fa-solid fa-code", ShowInMenu: true),
        new("建立小說試閱", "設定閱讀密碼與期限，產生受保護的試閱連結。", "/Functions/Preview", "fa-solid fa-lock", ShowInMenu: true),
        new("賽程表產生器", "建立單淘汰賽程，支援種子排位、比分與季軍戰。", "/Functions/BracketBuilder", "fa-solid fa-trophy"),
        new("排版整理與字數統計", "整理中文標點、引號、空格與段首縮排，並計算字數。", "/Functions/TextFormatter", "fa-solid fa-spell-check", ShowInMenu: true),
        new("判定助手", "寫安科、安價前先算判定機率、排結果表、模擬戰鬥勝率。", "/Functions/JudgeHelper", "fa-solid fa-dice-d20"),
        new("時間軸檢視器", "開啟時間軸 Markdown，看人物的地點、勢力變化與世界大事，並匯出 HTML。", "/Functions/Timeline", "fa-solid fa-timeline"),
    ];

    /// <summary>
    /// 頁首工具選單顯示的常用工具：<see cref="Tools"/> 中 <see cref="SiteToolLink.ShowInMenu"/> 為 true 的項目，
    /// 最多 <see cref="MaxMenuTools"/> 個
    /// </summary>
    public static IReadOnlyList<SiteToolLink> MenuTools { get; } =
        [.. Tools.Where(t => t.ShowInMenu).Take(MaxMenuTools)];
}
