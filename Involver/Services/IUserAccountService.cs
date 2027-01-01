#nullable enable

using DataAccess.Data;

namespace Involver.Services;

/// <summary>
/// 同時維護 AspNetUsers 與 Profiles 的帳號操作。
/// AspNetUsers.UserName 是用戶名的唯一來源，Profiles.UserName 只是顯示用副本，
/// 兩邊都必須透過這個服務一起修改，才不會不同步。
/// </summary>
public interface IUserAccountService
{
    /// <summary>
    /// 變更用戶名（同時改 AspNetUsers 與 Profiles）
    /// </summary>
    /// <param name="user">要變更的使用者</param>
    /// <param name="newUserName">新的用戶名</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>失敗原因；成功時為 null</returns>
    Task<string?> ChangeUserNameAsync(InvolverUser user, string newUserName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 從 Email 產生沒有人使用的用戶名，給外部登入註冊的會員。取 @ 前面的部分，去掉不能使用的字元並截到長度上限；
    /// 已經有人使用時，後面加上隨機數字。會員之後可以在帳號資料改一次
    /// </summary>
    /// <param name="email">會員填寫的 Email</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>用戶名。可能是保留的開頭，呼叫端要用 <see cref="UserAccountService.GetNewUserNameError"/> 檢查</returns>
    Task<string> CreateUserNameFromEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// 刪除帳號：匿名化並鎖定，保留作品、留言與 In 幣流水帳
    /// </summary>
    /// <param name="user">要刪除的使用者</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task AnonymizeAsync(InvolverUser user, CancellationToken cancellationToken = default);
}
