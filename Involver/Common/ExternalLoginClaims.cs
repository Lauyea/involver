using System.Security.Claims;

namespace Involver.Common;

/// <summary>
/// 外部登入（Google 等）額外對應的 claim。
/// </summary>
public static class ExternalLoginClaims
{
    /// <summary>
    /// 外部登入服務是否已經驗證過這個 Email（值為 <c>true</c>／<c>false</c>）。
    /// Google 的使用者資訊會回傳 <c>email_verified</c>（舊版 API 是 <c>verified_email</c>）。
    /// </summary>
    public const string EmailVerified = "urn:involver:email_verified";

    /// <summary>
    /// 外部登入服務是否已經驗證過這個 Email，而且跟使用者填的 Email 相同。
    /// </summary>
    /// <param name="principal">外部登入取得的使用者資訊</param>
    /// <param name="email">使用者填的 Email</param>
    /// <returns>已驗證而且相同時為 <c>true</c></returns>
    public static bool IsVerifiedEmail(ClaimsPrincipal principal, string email)
    {
        var providerEmail = principal.FindFirstValue(ClaimTypes.Email);
        var verified = principal.FindFirstValue(EmailVerified);

        return !string.IsNullOrWhiteSpace(email)
            && string.Equals(providerEmail, email.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(verified, "true", StringComparison.OrdinalIgnoreCase);
    }
}
