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

        /// <summary>
        /// 帳號存在而且驗證過 Email 時寄出重設密碼信
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>確認頁；Email 格式不正確時留在原頁</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(Input.Email);
                if (user != null && await _userManager.IsEmailConfirmedAsync(user))
                {
                    // 寄送失敗時 EmailSender 會寫 log
                    await _accountEmails.SendPasswordResetAsync(user, cancellationToken);
                }

                // 不論帳號存不存在、信有沒有寄成功，都顯示同一頁
                return RedirectToPage("./ForgotPasswordConfirmation");
            }

            return Page();
        }
    }
}