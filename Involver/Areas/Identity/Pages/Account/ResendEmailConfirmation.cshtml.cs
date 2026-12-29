using System.ComponentModel.DataAnnotations;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;
using Involver.Services.Email;
using Involver.Services.Recaptcha;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Involver.Areas.Identity.Pages.Account;

/// <summary>
/// 重寄 Email 驗證信。不論 Email 有沒有註冊都顯示相同的結果，避免被拿來確認某個 Email 有沒有註冊。
/// </summary>
/// <param name="userManager">用 Email 找帳號</param>
/// <param name="accountEmails">寄出驗證信</param>
[AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
[AllowAnonymous]
[RequireRecaptcha("ResendEmailConfirmation")]
[EnableRateLimiting(RateLimitPolicies.AccountEmail)]
public class ResendEmailConfirmationModel(
    UserManager<InvolverUser> userManager,
    IAccountEmailService accountEmails) : PageModel
{
    /// <summary>
    /// 表單輸入。
    /// </summary>
    [BindProperty]
    public InputModel Input { get; set; } = new();

    /// <summary>
    /// 表單已送出，顯示「如果 Email 已註冊而且還沒驗證，就會收到信」。
    /// </summary>
    public bool IsSubmitted { get; private set; }

    /// <summary>
    /// 重寄驗證信的表單。
    /// </summary>
    public class InputModel
    {
        /// <summary>
        /// 註冊時填的 Email。
        /// </summary>
        [Required(ErrorMessage = "請輸入 Email")]
        [EmailAddress(ErrorMessage = "Email 格式不正確")]
        [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
        [Display(Name = "Email")]
        public string Email { get; set; }
    }

    /// <summary>
    /// 顯示表單。
    /// </summary>
    /// <param name="email">預先填入的 Email（例如從登入頁帶過來）</param>
    public void OnGet(string email = null)
    {
        Input.Email = email;
    }

    /// <summary>
    /// 帳號存在而且還沒驗證時重寄驗證信。
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果頁面</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await userManager.FindByEmailAsync(Input.Email.Trim());
        if (user != null && !user.EmailConfirmed
            && !await accountEmails.SendEmailConfirmationAsync(user, cancellationToken))
        {
            ModelState.AddModelError(string.Empty, "驗證信寄送失敗，請稍後再試一次。");
            return Page();
        }

        IsSubmitted = true;
        return Page();
    }
}
