using System.Threading.RateLimiting;

using Microsoft.AspNetCore.RateLimiting;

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

    /// <summary>
    /// 建立小說試閱：每個來源每天 30 次 POST，GET 不限制。不用登入就能建立，每次都會寫入一筆資料。
    /// 另外有每 10 分鐘 10 次的上限，見 <see cref="CreateExtraLimiter"/>。
    /// </summary>
    public const string PreviewCreate = "preview-create";

    /// <summary>
    /// 不用登入、每次都要伺服器運算的工具頁（Markdown 轉換）：每個來源每分鐘 20 次 POST，GET 不限制。
    /// </summary>
    public const string ToolSubmit = "tool-submit";

    /// <summary>
    /// 只限制 POST 的分區：打開頁面不算次數，送出表單依來源（<see cref="AnonymousRateLimiter.GetClientKey"/>）計算，登入與否都一樣
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <param name="permitLimit">每個時間窗最多幾次</param>
    /// <param name="window">時間窗的長度</param>
    /// <returns>這個請求所屬的分區</returns>
    public static RateLimitPartition<string> LimitPosts(HttpContext httpContext, int permitLimit, TimeSpan window)
    {
        if (!HttpMethods.IsPost(httpContext.Request.Method))
        {
            return RateLimitPartition.GetNoLimiter("not-post");
        }

        return RateLimitPartition.GetFixedWindowLimiter(AnonymousRateLimiter.GetClientKey(httpContext), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            QueueLimit = 0,
            Window = window
        });
    }

    /// <summary>
    /// 替套用某個 policy 的頁面再加一個時間窗的上限（只限制 POST），和 <c>GlobalLimiter</c> 串在一起使用。
    /// 一個 policy 只能有一個限流器；用 <c>RateLimiter.CreateChained</c> 把兩個時間窗放進同一個分區行不通：
    /// 短的時間窗閒置後，整個分區會被回收，長的時間窗也跟著歸零
    /// </summary>
    /// <param name="policyName">頁面套用的 policy</param>
    /// <param name="permitLimit">每個時間窗最多幾次</param>
    /// <param name="window">時間窗的長度</param>
    /// <returns>限流器；沒有套用這個 policy 的請求不限制</returns>
    public static PartitionedRateLimiter<HttpContext> CreateExtraLimiter(string policyName, int permitLimit, TimeSpan window) =>
        PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == policyName
                ? LimitPosts(httpContext, permitLimit, window)
                : RateLimitPartition.GetNoLimiter("other-policy"));
}
