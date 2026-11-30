using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Areas.Identity.Pages.Account;

/// <summary>
/// 註冊後的「請到信箱收驗證信」頁面。不查詢帳號是否存在，避免被拿來確認某個 Email 有沒有註冊。
/// </summary>
[AllowAnonymous]
public class RegisterConfirmationModel : PageModel
{
    /// <summary>
    /// 收驗證信的 Email（只用來顯示）。
    /// </summary>
    public string Email { get; private set; }

    /// <summary>
    /// 驗證信是否寄送失敗。
    /// </summary>
    public bool SendFailed { get; private set; }

    /// <summary>
    /// 顯示寄信結果。
    /// </summary>
    /// <param name="email">收驗證信的 Email</param>
    /// <param name="sendFailed">驗證信是否寄送失敗</param>
    /// <returns>頁面</returns>
    public IActionResult OnGet(string email, bool sendFailed = false)
    {
        Email = email;
        SendFailed = sendFailed;
        return Page();
    }
}
