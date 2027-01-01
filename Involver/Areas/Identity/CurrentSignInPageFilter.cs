using DataAccess.Data;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Involver.Areas.Identity;

/// <summary>
/// 帳號管理與後台的頁面執行前，先確認登入狀態仍然有效（cookie 裡的 security stamp 和資料庫相同）；失效時登出並導回登入頁。
/// 其他頁面由 Identity 定期檢查（<see cref="SecurityStampValidatorOptions.ValidationInterval"/>）。
/// 帳號管理的頁面會變更帳號並續期登入狀態，後台的權限來自登入狀態裡的角色，角色變更後要立刻生效，所以每次都要檢查。
/// </summary>
/// <remarks>
/// 套用在 Identity 區域的整個 <c>/Account/Manage</c> 資料夾，以及整個 Admin 區域（見 Program.cs）。
/// 這些頁面對登入者自己的帳號呼叫會更新 security stamp 的 <see cref="UserManager{TUser}"/> 方法後，要接著呼叫
/// <see cref="SignInManager{TUser}.RefreshSignInAsync"/>，否則會員在下一頁就會被登出。
/// </remarks>
/// <param name="signInManager">登入管理</param>
public sealed class CurrentSignInPageFilter(SignInManager<InvolverUser> signInManager) : IAsyncPageFilter
{
    /// <inheritdoc />
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        // 查到的帳號會留在同一個 DbContext，頁面再讀一次帳號時不會多查一次資料庫
        if (await signInManager.ValidateSecurityStampAsync(context.HttpContext.User) != null)
        {
            await next();
            return;
        }

        await signInManager.SignOutAsync();

        // 只帶路徑：網址參數可能是 handler 名稱，登入後不應該直接執行
        var request = context.HttpContext.Request;
        var returnUrl = $"{request.PathBase}{request.Path}";
        context.Result = new RedirectToPageResult("/Account/Login", new { area = "Identity", returnUrl, notice = LoginNotice.SignInExpired });
    }
}
