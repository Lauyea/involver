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
    /// 寄出重設密碼信。
    /// </summary>
    /// <param name="user">要重設密碼的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendPasswordResetAsync(InvolverUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 寄出變更 Email 的確認信到新的地址。
    /// </summary>
    /// <param name="user">要變更 Email 的帳號</param>
    /// <param name="newEmail">新的 Email</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    Task<bool> SendEmailChangeConfirmationAsync(InvolverUser user, string newEmail, CancellationToken cancellationToken = default);
}
