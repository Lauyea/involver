using Microsoft.AspNetCore.HttpOverrides;

namespace Involver.Extensions;

/// <summary>
/// 反向代理（App Service 的前端）轉送標頭的設定
/// </summary>
public static class InvolverForwardedHeadersExtensions
{
    /// <summary>
    /// 從轉送標頭取得使用者的 IP 與原本的 scheme。App Service 的前端會先終止 TLS，容器收到的是 http，
    /// 要讀 X-Forwarded-Proto，網站產生的網址（外部登入的 redirect_uri、信件與邀請連結）才會是 https。
    /// 只取最右邊一筆（Azure 前端加上的），使用者自己偽造的前面幾筆不會被採用。
    /// </summary>
    /// <remarks>
    /// ASPNETCORE_FORWARDEDHEADERS_ENABLED 的 middleware 也讀這份選項，會蓋過平台的預設值，所以兩個標頭都要列出來。
    /// </remarks>
    /// <param name="services">服務</param>
    /// <returns>服務</returns>
    public static IServiceCollection ConfigureInvolverForwardedHeaders(this IServiceCollection services)
    {
        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });
    }
}