using DataAccess.Common;

namespace Involver.Services;

/// <summary>
/// 作品的成員名單，作者與成員看得到
/// </summary>
/// <param name="NovelId">小說 ID</param>
/// <param name="Visibility">誰能看</param>
/// <param name="CommentPolicy">誰能發言</param>
/// <param name="InviteToken">目前有效的邀請代碼，只給作者；還沒產生，或看的人是成員時為 null</param>
/// <param name="Author">作者</param>
/// <param name="Members">成員，先加入的在前面；不含作者</param>
public sealed record NovelRoster(
    int NovelId,
    NovelVisibility Visibility,
    NovelCommentPolicy CommentPolicy,
    string InviteToken,
    NovelRosterPerson Author,
    IReadOnlyList<NovelRosterPerson> Members);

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
