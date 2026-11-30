namespace Involver.Common;

/// <summary>
/// Rate limiter 的 policy 名稱，在 Program.cs 註冊，用 <c>[EnableRateLimiting]</c> 套用。
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>
    /// 預覽密碼驗證：每個 IP 每分鐘 15 次。
    /// </summary>
    public const string PreviewAuth = "preview-auth";

    /// <summary>
    /// 會建立帳號或寄信的帳號表單（註冊、忘記密碼、變更 Email、外部登入註冊）：每個 IP 每 10 分鐘 10 次 POST，GET 不限制。
    /// </summary>
    public const string AccountEmail = "account-email";
}
