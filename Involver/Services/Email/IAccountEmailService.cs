using DataAccess.Data;

namespace Involver.Services.Email;

/// <summary>
/// 帳號相關的信件：產生驗證碼與連結、套用信件範本，再寄出。
/// </summary>
public interface IAccountEmailService
{
    /// <summary>
    /// 寄出 Email 驗證信（註冊、外部登入註冊、重寄驗證信）。
    /// </summary>
    /// <param name="user">要驗證的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendEmailConfirmationAsync(InvolverUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 有人用已經註冊過的 Email 註冊時，寄信告訴信箱的主人帳號已經存在。
    /// 註冊頁不說明 Email 已經有帳號，只有信箱的主人知道。
    /// </summary>
    /// <param name="user">這個 Email 原本的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendAlreadyRegisteredAsync(InvolverUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 寄出重設密碼信。
    /// </summary>
    /// <param name="user">要重設密碼的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendPasswordResetAsync(InvolverUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 寄出設定密碼信，給只用外部登入、還沒有密碼的帳號。
    /// </summary>
    /// <param name="user">要設定密碼的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendPasswordSetupAsync(InvolverUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 寄出變更 Email 的確認信到新的地址。
    /// </summary>
    /// <param name="user">要變更 Email 的帳號</param>
    /// <param name="newEmail">新的 Email</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendEmailChangeConfirmationAsync(InvolverUser user, string newEmail, CancellationToken cancellationToken = default);
}
