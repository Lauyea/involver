using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Diagnostics;

namespace Involver.Common;

/// <summary>
/// 未登入流量的全域限流：每個 IP 每分鐘的請求數有上限，登入的使用者不限制（寫入 API 另外由 <see cref="MemberWriteLimiter"/> 限制）。
/// 在 Program.cs 設成 <c>RateLimiterOptions.GlobalLimiter</c>，要放在 <c>UseAuthentication</c> 之後才分得出是否登入；
/// 靜態檔案由 <c>MapStaticAssets().ShortCircuit()</c> 在 <c>UseRouting</c> 就回應，不會算進來。
/// </summary>
public static class AnonymousRateLimiter
{
    /// <summary>
    /// 設定值名稱：未登入時每個 IP 每分鐘可以送出的請求數（App Service 的應用程式設定寫成 <c>RateLimiting__AnonymousPermitPerMinute</c>）
    /// </summary>
    public const string PermitPerMinuteConfigKey = "RateLimiting:AnonymousPermitPerMinute";

    /// <summary>
    /// 沒有設定時的預設值：一般人瀏覽用不完，學校或行動網路共用 IP 也有餘裕；每秒超過 2 次的爬蟲會被擋下
    /// </summary>
    public const int DefaultPermitPerMinute = 120;

    /// <summary>
    /// 登入使用者共用的分區名稱，這個分區不限制
    /// </summary>
    private const string AuthenticatedPartition = "authenticated";

    /// <summary>
    /// 停用時共用的分區名稱
    /// </summary>
    private const string DisabledPartition = "disabled";

    /// <summary>
    /// 為了顯示 404 頁或錯誤頁而重新執行的請求共用的分區名稱，這個分區不限制
    /// </summary>
    private const string ReExecutedPartition = "re-executed";

    /// <summary>
    /// 建立全域限流器
    /// </summary>
    /// <param name="permitPerMinute">未登入時每個 IP 每分鐘可以送出的請求數；0 以下表示停用（緊急時可以用設定值關掉，不必重新部署）</param>
    /// <returns>依 IP 分區的限流器；登入的使用者不限制</returns>
    public static PartitionedRateLimiter<HttpContext> Create(int permitPerMinute)
    {
        if (permitPerMinute <= 0)
        {
            return PartitionedRateLimiter.Create<HttpContext, string>(_ => RateLimitPartition.GetNoLimiter(DisabledPartition));
        }

        return PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            // 404 頁（NotFoundPageExtensions）與錯誤頁（UseExceptionHandler）由同一個請求重新執行產生，第一次執行時已經算過次數；
            // 再算一次的話，額度用完時 500 會變成 429。這兩個 feature 由 middleware 設定，使用者不能自己帶；直接打開 /NotFound 或 /Error 照樣限制
            if (httpContext.Features.Get<IStatusCodeReExecuteFeature>() is not null
                || httpContext.Features.Get<IExceptionHandlerFeature>() is not null)
            {
                return RateLimitPartition.GetNoLimiter(ReExecutedPartition);
            }

            var clientIp = GetAnonymousPartitionKey(httpContext);
            if (clientIp is null)
            {
                return RateLimitPartition.GetNoLimiter(AuthenticatedPartition);
            }

            return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitPerMinute,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1)
            });
        });
    }

    /// <summary>
    /// 取得未登入請求的分區（IP）；登入的使用者回傳 null，表示不限制
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <returns>來源的分區鍵（見 <see cref="GetClientKey"/>）；登入時是 null</returns>
    public static string GetAnonymousPartitionKey(HttpContext httpContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            return null;
        }

        return GetClientKey(httpContext);
    }

    /// <summary>
    /// 代表請求來源的鍵：IPv4 用完整位址；IPv6 用前 64 位元（一個使用者通常握有整個 /64，逐一換位址就能繞過限流）
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <returns>IPv4 位址、<c>IPv6 前綴/64</c>，取不到 IP 時是 <c>unknown</c></returns>
    public static string GetClientKey(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return "unknown";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip.ToString();
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
