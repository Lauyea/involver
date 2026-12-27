using DataAccess.Common;

namespace Involver.Services.NotificationSetterService;

/// <summary>
/// 通知頁的分類（Issue #295）。只用在畫面的篩選，不存進資料庫
/// </summary>
public enum NotificationCategory
{
    /// <summary>別人對你的內容的回應：評論、留言、按讚</summary>
    Interaction,

    /// <summary>追蹤的作品與參與的投票：新章節、新文章、開放安價與投票、投票結果</summary>
    Updates,

    /// <summary>成就、意見回饋與一般的系統通知</summary>
    System,
}

/// <summary>
/// 通知分類的定義：每種通知屬於哪個分類、畫面上的名稱與網址參數。
/// 追蹤通知上線後「作品更新」會遠多於互動，分類讓別人回覆你的通知不會被擠掉
/// </summary>
public static class NotificationCategories
{
    /// <summary>
    /// 畫面上依序顯示的分類、名稱、網址參數與圖示
    /// </summary>
    public static readonly IReadOnlyList<(NotificationCategory Category, string Label, string Slug, string Icon)> All =
    [
        (NotificationCategory.Interaction, "互動", "interaction", "fa-comments"),
        (NotificationCategory.Updates, "作品更新", "updates", "fa-book-open"),
        (NotificationCategory.System, "系統", "system", "fa-gear"),
    ];

    /// <summary>
    /// 通知種類所屬的分類；沒有列出的種類（包含之後新增的）歸到系統
    /// </summary>
    /// <param name="type">通知種類</param>
    /// <returns>分類</returns>
    public static NotificationCategory Of(NotificationType type) => type switch
    {
        NotificationType.Comment or NotificationType.Reply
            or NotificationType.CommentAgreed or NotificationType.ReplyAgreed => NotificationCategory.Interaction,
        NotificationType.VotingResult or NotificationType.NewEpisode or NotificationType.NewArticle
            or NotificationType.AnkaOpened or NotificationType.VotingOpened => NotificationCategory.Updates,
        _ => NotificationCategory.System,
    };

    /// <summary>
    /// 分類包含的通知種類
    /// </summary>
    /// <param name="category">分類</param>
    /// <returns>通知種類</returns>
    public static List<NotificationType> TypesOf(NotificationCategory category)
        => Enum.GetValues<NotificationType>().Where(t => Of(t) == category).ToList();

    /// <summary>
    /// 從網址參數取得分類；空白或不認得時為 null（全部）
    /// </summary>
    /// <param name="slug">網址參數，例如 <c>updates</c></param>
    /// <returns>分類</returns>
    public static NotificationCategory? Parse(string slug)
    {
        foreach (var item in All)
        {
            if (string.Equals(item.Slug, slug, StringComparison.OrdinalIgnoreCase))
            {
                return item.Category;
            }
        }

        return null;
    }

    /// <summary>
    /// 分類的網址參數
    /// </summary>
    /// <param name="category">分類；null 代表全部</param>
    /// <returns>網址參數；全部時為 null</returns>
    public static string ToSlug(NotificationCategory? category)
        => category is { } value ? All.First(item => item.Category == value).Slug : null;

    /// <summary>
    /// 分類沒有通知時，空狀態的說明文字（通知頁與導覽列的下拉選單共用）
    /// </summary>
    /// <param name="category">分類；null 代表全部</param>
    /// <returns>說明文字</returns>
    public static string EmptyText(NotificationCategory? category) => category switch
    {
        NotificationCategory.Interaction => "有人評論你的作品、在你的評論底下留言，或讚你的評論與留言時，會在這裡通知你。",
        NotificationCategory.Updates => "追蹤的作品或作者有新章節、新文章，追蹤的作品開放安價或投票，或你投過的投票結束時，會在這裡通知你。",
        NotificationCategory.System => "獲得成就、意見回饋被接受等網站的通知會出現在這裡。",
        _ => "有人回應你的內容、追蹤的作品更新，或你投過的投票結束時，會在這裡通知你。",
    };
}
