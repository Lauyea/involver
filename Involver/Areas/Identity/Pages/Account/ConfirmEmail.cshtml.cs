using System.Text;

using DataAccess.Data;

using Involver.Services.Profiles;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace Involver.Areas.Identity.Pages.Account;

/// <summary>
/// 點驗證信連結後的頁面：驗證成功才建立 Profile 並發註冊獎勵。
/// </summary>
/// <param name="userManager">驗證 Email</param>
/// <param name="profileSetup">建立 Profile（已經有就不重複建立）</param>
/// <param name="logger">記錄建立 Profile 失敗</param>
[AllowAnonymous]
public class ConfirmEmailModel(
    UserManager<InvolverUser> userManager,
    IProfileSetupService profileSetup,
    ILogger<ConfirmEmailModel> logger) : PageModel
{
    /// <summary>
    /// Email 是否已經完成驗證（這次驗證成功，或之前就驗證過）。
    /// </summary>
    public bool IsConfirmed { get; private set; }

    /// <summary>
    /// 驗證連結被點第二次，Email 之前就已經驗證過。
    /// </summary>
    public bool WasAlreadyConfirmed { get; private set; }

    /// <summary>
    /// Email 驗證成功，但是 Profile 沒有建立。登入時會再建立一次
    /// </summary>
    public bool IsProfileMissing { get; private set; }

    /// <summary>
    /// 驗證 Email。
    /// </summary>
    /// <param name="userId">帳號 ID</param>
    /// <param name="code">Base64Url 編碼的驗證碼</param>
    /// <param name="cancellationToken">取消權杖。只在開始前檢查，驗證之後的步驟要做完</param>
    /// <returns>驗證結果頁面</returns>
    public async Task<IActionResult> OnGetAsync(string userId, string code, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == null || code == null)
        {
            return RedirectToPage("/Index");
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return Page();
        }

        if (user.EmailConfirmed)
        {
            // 連結點第二次：第一次已經建立 Profile。這裡沒有驗證碼的檢查，所以不能建立 Profile 或發獎勵
            IsConfirmed = true;
            WasAlreadyConfirmed = true;
            return Page();
        }

        IdentityResult result;
        try
        {
            var decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
            result = await userManager.ConfirmEmailAsync(user, decoded);
        }
        catch (FormatException)
        {
            // 網址被截斷或改過，驗證碼無法還原
            result = IdentityResult.Failed();
        }

        if (!result.Succeeded)
        {
            return Page();
        }

        IsConfirmed = true;
        try
        {
            // 驗證結果已經存檔，使用者離開頁面也要把 Profile 建立完，所以不跟著 request 取消
            await profileSetup.EnsureProfileAsync(user, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // 連結不能再用一次，顯示錯誤頁會讓使用者以為驗證失敗
            logger.LogError(ex, "Failed to create the profile for user {UserId} after email confirmation.", user.Id);
            IsProfileMissing = true;
        }

        return Page();
    }
}
