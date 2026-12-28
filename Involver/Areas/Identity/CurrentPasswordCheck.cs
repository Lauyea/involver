#nullable enable

using DataAccess.Data;

using Involver.Common;
using Involver.Extensions;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Areas.Identity;

/// <summary>
/// 已登入的會員在帳號管理頁面輸入目前的密碼時的檢查，和登入頁共用失敗次數與鎖定
/// </summary>
public static class CurrentPasswordCheck
{
    /// <summary>
    /// 檢查目前的密碼。輸錯時留在原頁並說明規則；帳號已經鎖定，或這次達到上限時，登出並導回登入頁
    /// </summary>
    /// <param name="page">要檢查密碼的頁面</param>
    /// <param name="signInManager">登入管理</param>
    /// <param name="user">登入的帳號</param>
    /// <param name="password">輸入的密碼</param>
    /// <param name="logger">記錄失敗與鎖定</param>
    /// <param name="cancellationToken">取消權杖。只在開始前檢查，<see cref="UserManager{TUser}"/> 的方法不接受參數，用的是同一個請求的權杖</param>
    /// <returns>密碼不正確時要回傳的結果；正確時為 null</returns>
    public static async Task<IActionResult?> CheckCurrentPasswordAsync(
        this PageModel page,
        SignInManager<InvolverUser> signInManager,
        InvolverUser user,
        string password,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            return null;
        }

        if (result.IsLockedOut)
        {
            logger.LogWarning(LogEventIds.AccountLockedOut, "User account locked out while confirming the current password.");
            await signInManager.SignOutAsync();
            return page.RedirectToPage("/Account/Login", new { area = "Identity", notice = LoginNotice.LockedOut });
        }

        logger.LogInformation(LogEventIds.LoginFailed, "Current password check failed.");
        page.ModelState.AddModelError(string.Empty, $"目前的密碼不正確。{signInManager.Options.Lockout.ToRuleDescription()}");
        return page.Page();
    }
}
