using DataAccess.Common;

namespace Involver.Services;

/// <summary>
/// 作品的一位成員
/// </summary>
/// <param name="ProfileId">成員</param>
/// <param name="UserName">用戶名</param>
/// <param name="JoinedAt">加入的時間（UTC）</param>
public sealed record NovelMemberItem(string ProfileId, string UserName, DateTime JoinedAt);

/// <summary>
/// 作者的成員管理頁
/// </summary>
/// <param name="NovelId">小說 ID</param>
/// <param name="Title">小說標題</param>
/// <param name="Visibility">誰能看</param>
/// <param name="CommentPolicy">誰能發言</param>
/// <param name="InviteToken">目前有效的邀請代碼；沒有時為 null</param>
/// <param name="Members">成員，先加入的在前面</param>
public sealed record NovelMemberPageData(
    int NovelId,
    string Title,
    NovelVisibility Visibility,
    NovelCommentPolicy CommentPolicy,
    string InviteToken,
    IReadOnlyList<NovelMemberItem> Members)
{
    /// <summary>
    /// 成員已滿，邀請連結暫時不能加入
    /// </summary>
    public bool IsFull => Members.Count >= Parameters.MaxNovelMembers;
}

/// <summary>
/// 作品頁的成員名單，作者與成員看得到
/// </summary>
/// <param name="NovelId">小說 ID</param>
/// <param name="Title">小說標題</param>
/// <param name="IsPrivate">是否為私人房間</param>
/// <param name="ViewerId">目前的使用者，名單上標示「你」</param>
/// <param name="Author">作者</param>
/// <param name="Members">成員，先加入的在前面</param>
public sealed record NovelRoster(int NovelId, string Title, bool IsPrivate, string ViewerId, NovelRosterPerson Author, IReadOnlyList<NovelRosterPerson> Members)
{
    /// <summary>
    /// 目前的使用者是作者：可以管理成員，不能退出
    /// </summary>
    public bool IsAuthor => ViewerId == Author.ProfileId;

    /// <summary>
    /// 退出按鈕的文字：只有私人房間會叫做房間
    /// </summary>
    public string LeaveLabel => IsPrivate ? "退出私人房間" : "退出成員名單";

    /// <summary>
    /// 退出前的確認訊息，說明退出後的影響
    /// </summary>
    public string LeaveConfirm => IsPrivate
        ? $"要退出私人房間《{Title}》嗎？退出後看不到裡面的內容，要有作者的邀請連結才能再加入。之前的留言會保留。"
        : $"要退出《{Title}》的成員名單嗎？要有作者的邀請連結才能再加入。之前的留言會保留。";
}

/// <summary>
/// 成員名單上的一個人
/// </summary>
/// <param name="ProfileId">會員</param>
/// <param name="UserName">用戶名</param>
/// <param name="ImageUrl">頭像；沒有設定時為 null</param>
public sealed record NovelRosterPerson(string ProfileId, string UserName, string ImageUrl);

/// <summary>
/// 登入者能不能用邀請連結加入
/// </summary>
public enum InviteState
{
    /// <summary>可以加入</summary>
    Open,

    /// <summary>成員已滿</summary>
    Full,

    /// <summary>已經是成員，或是作者本人</summary>
    AlreadyIn
}

/// <summary>
/// 打開邀請連結看到的資料
/// </summary>
/// <param name="NovelId">小說 ID</param>
/// <param name="Title">小說標題</param>
/// <param name="AuthorId">作者</param>
/// <param name="AuthorName">作者的用戶名</param>
/// <param name="Visibility">誰能看</param>
/// <param name="State">能不能加入</param>
public sealed record NovelInvitation(int NovelId, string Title, string AuthorId, string AuthorName, NovelVisibility Visibility, InviteState State);

/// <summary>
/// 用邀請連結加入的結果
/// </summary>
/// <param name="NovelId">小說 ID；連結失效時為 null</param>
/// <param name="IsFull">因為成員已滿而沒有加入</param>
public sealed record JoinResult(int? NovelId, bool IsFull = false);
