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
[AllowAnonymous]
public class ConfirmEmailModel(
    UserManager<InvolverUser> userManager,
    IProfileSetupService profileSetup) : PageModel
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
    /// 驗證 Email。
    /// </summary>
    /// <param name="userId">帳號 ID</param>
    /// <param name="code">Base64Url 編碼的驗證碼</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>驗證結果頁面</returns>
    public async Task<IActionResult> OnGetAsync(string userId, string code, CancellationToken cancellationToken)
    {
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

        await profileSetup.EnsureProfileAsync(user, cancellationToken);
        IsConfirmed = true;
        return Page();
    }
}
