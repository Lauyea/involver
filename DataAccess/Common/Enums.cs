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

    /// <summary>你投過的投票結束了（Issue #295），或你的作品有投票結束，提醒你標記排定的下一集</summary>
    [Display(Name = "投票結果")]
    VotingResult = 8,

    /// <summary>追蹤的作品或作者發布了新章節，或你投過票的投票寫成了下一集（Issue #295）</summary>
    [Display(Name = "新章節")]
    NewEpisode = 9,

    /// <summary>追蹤的作者發表了新文章（Issue #295）</summary>
    [Display(Name = "新文章")]
    NewArticle = 10,

    /// <summary>作者把你設為系列的核心讀者，或調整了核心讀者名單（Issue #340）</summary>
    [Display(Name = "核心讀者")]
    CoreReader = 11,

    /// <summary>角色投稿：收到投稿、投稿被採用或沒有採用、投稿的角色出場（Issue #340）</summary>
    [Display(Name = "角色投稿")]
    CharacterSubmission = 12,

    /// <summary>影響回流：參與過的支線結果被主線引用（Issue #340）</summary>
    [Display(Name = "影響回流")]
    ResultCited = 13,

    /// <summary>追蹤的作品，或你提過安價的章節，作者開放了新的安價（Issue #425）</summary>
    [Display(Name = "開放安價")]
    AnkaOpened = 14,

    /// <summary>追蹤的作品，或你參加過的章節，作者在評論裡開了新的投票（Issue #426）</summary>
    [Display(Name = "開放投票")]
    VotingOpened = 15,

    /// <summary>私人房間與成員：有人加入、被移除，或作品改了誰能看（Issue #396）</summary>
    [Display(Name = "作品成員")]
    NovelMembership = 16
}

/// <summary>
/// 誰能看作品（Issue #396）
/// </summary>
public enum NovelVisibility : byte
{
    /// <summary>所有人</summary>
    [Display(Name = "公開")]
    Public = 0,

    /// <summary>只有成員，也就是私人房間</summary>
    [Display(Name = "只有成員")]
    MembersOnly = 1
}

/// <summary>
/// 誰能在作品裡發言：評論、回覆與安價（Issue #396）
/// </summary>
public enum NovelCommentPolicy : byte
{
    /// <summary>所有登入的人</summary>
    [Display(Name = "所有登入的人")]
    Everyone = 0,

    /// <summary>只有成員；非成員仍可以投票與按讚</summary>
    [Display(Name = "只有成員")]
    MembersOnly = 1
}

/// <summary>
/// 投稿角色的審閱狀態（Issue #340）
/// </summary>
public enum CharacterSubmissionStatus
{
    /// <summary>等待作者處理</summary>
    [Display(Name = "等待作者回覆")]
    Pending = 0,

    /// <summary>作者採用</summary>
    [Display(Name = "已採用")]
    Adopted = 1,

    /// <summary>作者這次沒有採用</summary>
    [Display(Name = "這次沒有採用")]
    Returned = 2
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
/// <summary>
/// 小說在系列裡的定位（Issue #340）。不在系列裡的小說不顯示定位。
/// </summary>
/// <remarks>
/// 數值會存進資料庫，只能往後新增，不要改既有的數值。
/// </remarks>
public enum NovelSeriesRole
{
    /// <summary>
    /// 主線：作者完全掌控
    /// </summary>
    [Display(Name = "主線")]
    MainLine = 0,

    /// <summary>
    /// 正典支線：互動結果成為正式設定，主線可以引用
    /// </summary>
    [Display(Name = "正典支線")]
    CanonSideStory = 1,

    /// <summary>
    /// IF／番外：結果不影響世界
    /// </summary>
    [Display(Name = "IF／番外")]
    IfStory = 2
}

/// <summary>
/// 支線的狀態（Issue #340）。只有定位是支線的小說才顯示。
/// </summary>
/// <remarks>
/// 數值會存進資料庫，只能往後新增，不要改既有的數值。預設的「進行中」是 0，既有資料不用回填。
/// </remarks>
public enum SideStoryStatus
{
    /// <summary>
    /// 進行中
    /// </summary>
    [Display(Name = "進行中")]
    InProgress = 0,

    /// <summary>
    /// 招募中：還在募集角色或讀者，故事還沒開始
    /// </summary>
    [Display(Name = "招募中")]
    Recruiting = 1,

    /// <summary>
    /// 已完結。只用在顯示：由小說的「完結」決定（見 <see cref="NovelSeriesRoleExtensions.WithEnd"/>），作品定位不再存這個值
    /// </summary>
    [Display(Name = "已完結")]
    Completed = 2
}

/// <summary>
/// <see cref="NovelSeriesRole"/> 與 <see cref="SideStoryStatus"/> 的輔助方法
/// </summary>
public static class NovelSeriesRoleExtensions
{
    /// <summary>
    /// 是否為支線（正典支線或 IF／番外）
    /// </summary>
    /// <param name="role">定位</param>
    /// <returns>是支線時為 true</returns>
    public static bool IsSideStory(this NovelSeriesRole role) => role != NovelSeriesRole.MainLine;

    /// <summary>
    /// 定位的顯示名稱
    /// </summary>
    /// <param name="role">定位</param>
    /// <returns>主線、正典支線或 IF／番外</returns>
    public static string ToLabel(this NovelSeriesRole role) => role switch
    {
        NovelSeriesRole.CanonSideStory => "正典支線",
        NovelSeriesRole.IfStory => "IF／番外",
        _ => "主線",
    };

    /// <summary>
    /// 支線狀態的顯示名稱
    /// </summary>
    /// <param name="status">狀態</param>
    /// <returns>招募中、進行中或已完結</returns>
    public static string ToLabel(this SideStoryStatus status) => status switch
    {
        SideStoryStatus.Recruiting => "招募中",
        SideStoryStatus.Completed => "已完結",
        _ => "進行中",
    };

    /// <summary>
    /// 讀者看到的支線狀態：完結只看小說的「完結」（<c>Novel.End</c>），作者只要設定一次。
    /// 存檔的狀態只記錄完結前是招募中還是進行中；舊資料存成已完結、小說卻沒有完結時算進行中
    /// </summary>
    /// <param name="stored">存檔的支線狀態</param>
    /// <param name="end">小說是否已完結</param>
    /// <returns>小說已完結時為已完結，否則為招募中或進行中</returns>
    public static SideStoryStatus WithEnd(this SideStoryStatus stored, bool end) => end
        ? SideStoryStatus.Completed
        : stored == SideStoryStatus.Completed ? SideStoryStatus.InProgress : stored;
}
