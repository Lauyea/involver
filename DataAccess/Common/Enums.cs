using System.ComponentModel.DataAnnotations;

namespace DataAccess.Common;

// Voting enums
/// <summary>
/// 投票政策。
/// 自由模式可以自由選擇投票的價值。平等模式每張選票價值相同。
/// </summary>
public enum PolicyType
{
    Equality, Liberty
}
/// <summary>
/// 是否為競標模式。
/// 競標模式的話，可以出錢設置選項。
/// </summary>
public enum ModeType
{
    Normal, Bidding
}
/// <summary>
/// 投票截止的依據。
/// 限時：有限定時間內才能投票。
/// 限量：有限定投票數量。
/// 限值：有限定數值的投票。
/// </summary>
public enum LimitType
{
    Time, Number, Value
}

// 文章類型
public enum ArticleType
{
    [Display(Name = "一般文章")]
    General,

    [Display(Name = "公告")]
    Announcement,

    [Display(Name = "意見回饋")]
    Feedback
}

/// <summary>
/// 通知種類，決定通知的圖示與連結方式。
/// </summary>
/// <remarks>
/// 數值會存進資料庫，只能往後新增，不要改既有的數值。
/// </remarks>
public enum NotificationType
{
    /// <summary>舊資料或一般系統通知</summary>
    [Display(Name = "一般")]
    General = 0,

    /// <summary>有人評論了你的作品</summary>
    [Display(Name = "評論")]
    Comment = 1,

    /// <summary>有人在你的評論底下留言</summary>
    [Display(Name = "留言")]
    Reply = 2,

    /// <summary>你的評論被讚</summary>
    [Display(Name = "評論被讚")]
    CommentAgreed = 3,

    /// <summary>你的留言被讚</summary>
    [Display(Name = "留言被讚")]
    ReplyAgreed = 4,

    /// <summary>你的意見回饋被接受</summary>
    [Display(Name = "意見被接受")]
    FeedbackAccepted = 5,

    /// <summary>獲得成就</summary>
    [Display(Name = "成就")]
    Achievement = 6,

    /// <summary>成就改版的大放送：未讀時登入後顯示一次彙總對話框</summary>
    [Display(Name = "成就大放送")]
    AchievementGiveaway = 7,

    /// <summary>你投過的投票結束了（Issue #295）</summary>
    [Display(Name = "投票結果")]
    VotingResult = 8,

    /// <summary>追蹤的作品或作者發布了新章節，或你投過票的投票寫成了下一集（Issue #295）</summary>
    [Display(Name = "新章節")]
    NewEpisode = 9,

    /// <summary>追蹤的作者發表了新文章（Issue #295）</summary>
    [Display(Name = "新文章")]
    NewArticle = 10
}

// 標籤 Enums
/// <summary>
/// 標籤狀態。
/// 待審標籤會顯示在作品上，但不會出現在建議清單、標籤搜尋和標籤雲裡。
/// </summary>
public enum TagStatus
{
    /// <summary>
    /// 正式
    /// </summary>
    [Display(Name = "正式")]
    Approved = 0,

    /// <summary>
    /// 待審
    /// </summary>
    [Display(Name = "待審")]
    Pending = 1
}

/// <summary>
/// 標籤使用的作品類型。小說和文章共用同一張標籤表，但使用次數、上限分開計算。
/// </summary>
public enum TagTarget
{
    /// <summary>
    /// 小說
    /// </summary>
    Novel,

    /// <summary>
    /// 文章
    /// </summary>
    Article
}

/// <summary>
/// 分類適用的作品類型（可複選）。例如奇幻適用小說，散文、評論只適用文章
/// </summary>
[Flags]
public enum CategoryScope : byte
{
    /// <summary>
    /// 不是分類
    /// </summary>
    [Display(Name = "無")]
    None = 0,

    /// <summary>
    /// 小說
    /// </summary>
    [Display(Name = "小說")]
    Novel = 1,

    /// <summary>
    /// 文章
    /// </summary>
    [Display(Name = "文章")]
    Article = 2,

    /// <summary>
    /// 小說與文章
    /// </summary>
    [Display(Name = "小說與文章")]
    All = Novel | Article,
}

/// <summary>
/// <see cref="CategoryScope"/> 的輔助方法
/// </summary>
public static class CategoryScopeExtensions
{
    /// <summary>
    /// 作品類型對應的分類範圍
    /// </summary>
    /// <param name="target">作品類型</param>
    /// <returns>分類範圍</returns>
    public static CategoryScope ToCategoryScope(this TagTarget target) =>
        target == TagTarget.Novel ? CategoryScope.Novel : CategoryScope.Article;
}