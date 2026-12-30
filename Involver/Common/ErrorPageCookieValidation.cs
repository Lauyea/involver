using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics;

namespace Involver.Common;

/// <summary>
/// 錯誤頁不確認登入狀態。Identity 每 30 分鐘要查一次資料庫確認登入仍然有效；資料庫出錯時，
/// 重新執行錯誤頁會再查一次、再失敗一次，登入中的讀者就只看到空白畫面
/// </summary>
public static class ErrorPageCookieValidation
{
    /// <summary>
    /// 包住原本的檢查：顯示錯誤頁時不查資料庫，當成未登入（cookie 保留，下一個請求照常檢查）；其他請求照原本的檢查
    /// </summary>
    /// <remarks>
    /// 驗證的結果在同一個 scope 只會算一次，所以要搭配 <c>UseExceptionHandler</c> 的 <c>createScopeForErrors: true</c>，
    /// 否則錯誤頁會直接拿到第一次失敗的結果，不會執行到這裡
    /// </remarks>
    /// <param name="validate">原本的檢查（Identity 的 security stamp）</param>
    /// <returns>設成 <see cref="CookieAuthenticationEvents.OnValidatePrincipal"/> 的函式</returns>
    public static Func<CookieValidatePrincipalContext, Task> SkipOnErrorPage(Func<CookieValidatePrincipalContext, Task> validate)
    {
        return context =>
        {
            if (context.HttpContext.Features.Get<IExceptionHandlerFeature>() is null)
            {
                return validate(context);
            }

            context.RejectPrincipal();
            return Task.CompletedTask;
        };
    }
}
