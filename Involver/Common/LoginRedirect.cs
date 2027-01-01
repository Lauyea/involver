#nullable enable

using Microsoft.AspNetCore.Http.Extensions;

namespace Involver.Common;

/// <summary>
/// 未登入的人打開需要登入的頁面時，導到登入頁的網址
/// </summary>
public static class LoginRedirect
{
    private const string LoginPath = "/Identity/Account/Login";

    /// <summary>
    /// Razor Pages 指定 handler 的網址參數
    /// </summary>
    private const string HandlerParameter = "handler";

    /// <summary>
    /// 組出登入頁的網址，登入後回到原本的頁面
    /// </summary>
    /// <param name="request">需要登入的請求</param>
    /// <returns>帶有 <c>returnUrl</c> 的登入頁網址</returns>
    public static string GetLoginUrl(HttpRequest request)
    {
        // 去掉 handler：登入後只回到頁面，不重新執行原本的操作（表單送出時登入過期，網址也會帶著 handler）
        var query = new QueryBuilder(request.Query.Where(q => !q.Key.Equals(HandlerParameter, StringComparison.OrdinalIgnoreCase)));
        var returnUrl = $"{request.PathBase}{request.Path}{query}";
        return $"{request.PathBase}{LoginPath}{QueryString.Create("returnUrl", returnUrl)}";
    }
}
