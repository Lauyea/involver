using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;
using Involver.Services.Email;
using Involver.Services.Recaptcha;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Involver.Areas.Identity.Pages.Account.Manage
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [RequireRecaptcha("ChangeEmail")]
    [EnableRateLimiting(RateLimitPolicies.AccountEmail)]
    public partial class EmailModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly IAccountEmailService _accountEmails;

        public EmailModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            IAccountEmailService accountEmails)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _accountEmails = accountEmails;
        }

        public string Username { get; set; }

        public string Email { get; set; }

        public bool IsEmailConfirmed { get; set; }

        [TempData]
        public string StatusMessage { get; set; }

        [BindProperty]
        public InputModel Input { get; set; }

        public class InputModel
        {
            [Required]
            [EmailAddress]
            [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "新信箱")]
            public string NewEmail { get; set; }
        }

        private async Task LoadAsync(InvolverUser user)
        {
            var email = await _userManager.GetEmailAsync(user);
            Email = email;

            Input = new InputModel
            {
                NewEmail = email,
            };

            IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
        }

        public async Task<IActionResult> OnGetAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            await LoadAsync(user);
            return Page();
        }

        public async Task<IActionResult> OnPostChangeEmailAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (!ModelState.IsValid)
            {
                await LoadAsync(user);
                return Page();
            }

            var email = await _userManager.GetEmailAsync(user);
            if (Input.NewEmail != email)
            {
                // 驗證碼要先轉成 Base64Url：ConfirmEmailChange 會用 Base64UrlDecode 還原，以前沒有轉，變更 Email 一定會失敗
                StatusMessage = await _accountEmails.SendEmailChangeConfirmationAsync(user, Input.NewEmail, HttpContext.RequestAborted)
                    ? "已寄出確認信，請到新的信箱點連結完成變更。"
                    : "Error 確認信寄送失敗，請稍後再試一次。";
                return RedirectToPage();
            }

            StatusMessage = "Email 沒有變更。";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostSendVerificationEmailAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (!ModelState.IsValid)
            {
                await LoadAsync(user);
                return Page();
            }

            StatusMessage = await _accountEmails.SendEmailConfirmationAsync(user, HttpContext.RequestAborted)
                ? "已寄出驗證信，請到信箱收信。"
                : "Error 驗證信寄送失敗，請稍後再試一次。";
            return RedirectToPage();
        }
    }
}