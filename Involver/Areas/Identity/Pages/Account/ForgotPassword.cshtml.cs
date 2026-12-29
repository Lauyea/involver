using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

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

namespace Involver.Areas.Identity.Pages.Account
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [AllowAnonymous]
    [RequireRecaptcha("ForgotPassword")]
    [EnableRateLimiting(RateLimitPolicies.AccountEmail)]
    public class ForgotPasswordModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly IAccountEmailService _accountEmails;

        public ForgotPasswordModel(UserManager<InvolverUser> userManager, IAccountEmailService accountEmails)
        {
            _userManager = userManager;
            _accountEmails = accountEmails;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public class InputModel
        {
            [Required]
            [EmailAddress]
            [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            public string Email { get; set; }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(Input.Email);
                if (user == null || !(await _userManager.IsEmailConfirmedAsync(user)))
                {
                    // Don't reveal that the user does not exist or is not confirmed
                    return RedirectToPage("./ForgotPasswordConfirmation");
                }

                if (!await _accountEmails.SendPasswordResetAsync(user, HttpContext.RequestAborted))
                {
                    ModelState.AddModelError(string.Empty, "重設密碼信寄送失敗，請稍後再試一次。");
                    return Page();
                }

                return RedirectToPage("./ForgotPasswordConfirmation");
            }

            return Page();
        }
    }
}