namespace Involver.Models.ViewModels.Api;

/// <summary>
/// 作品的成員名單（Issue #396），成員名單對話框用它顯示
/// </summary>
/// <param name="IsAuthor">目前的使用者是作者：可以移除成員、管理邀請連結</param>
/// <param name="IsPrivate">只有成員能看</param>
/// <param name="IsRestricted">只有成員能發言（私人房間一定是）</param>
/// <param name="InviteUrl">完整的邀請連結，只給作者；還沒產生時為 null</param>
/// <param name="Author">作者</param>
/// <param name="Members">成員，不含作者</param>
public sealed record NovelMembersDto(
    bool IsAuthor,
    bool IsPrivate,
    bool IsRestricted,
    string InviteUrl,
    NovelMemberDto Author,
    IReadOnlyList<NovelMemberDto> Members);

/// <summary>
/// 成員名單上的一個人
/// </summary>
/// <param name="Id">會員 ID</param>
/// <param name="Name">用戶名</param>
/// <param name="ImageUrl">頭像</param>
/// <param name="ProfileUrl">個人檔案的網址</param>
/// <param name="IsYou">是不是目前的使用者</param>
public sealed record NovelMemberDto(string Id, string Name, string ImageUrl, string ProfileUrl, bool IsYou);

/// <summary>
/// 退出作品的結果
/// </summary>
/// <param name="RedirectUrl">接著要到的頁面：還看得到作品時是作品頁，看不到時是追蹤的作品</param>
public sealed record LeaveNovelDto(string RedirectUrl);
