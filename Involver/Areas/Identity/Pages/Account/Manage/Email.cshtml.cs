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
using Microsoft.AspNetCore.Mvc.ModelBinding;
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
        private readonly ILogger<EmailModel> _logger;

        public EmailModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            IAccountEmailService accountEmails,
            ILogger<EmailModel> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _accountEmails = accountEmails;
            _logger = logger;
        }

        public string Username { get; set; }

        public string Email { get; set; }

        public bool IsEmailConfirmed { get; set; }

        /// <summary>
        /// 帳號是否有密碼；沒有時要先設定密碼才能變更 Email
        /// </summary>
        public bool HasPassword { get; private set; }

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

            /// <summary>
            /// 目前的密碼
            /// </summary>
            [Required]
            [DataType(DataType.Password)]
            [StringLength(Parameters.CurrentPasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "目前的密碼")]
            public string Password { get; set; }
        }

        /// <summary>
        /// 讀出頁面要顯示的帳號資料
        /// </summary>
        /// <param name="user">登入的帳號</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task LoadAsync(InvolverUser user, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var email = await _userManager.GetEmailAsync(user);
            Email = email;

            Input = new InputModel
            {
                NewEmail = email,
            };

            IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
            HasPassword = await _userManager.HasPasswordAsync(user);
        }

        /// <summary>
        /// 顯示目前的 Email 與變更的表單
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；找不到使用者時為 404</returns>
        public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            await LoadAsync(user, cancellationToken);
            return Page();
        }

        /// <summary>
        /// 確認目前的密碼後，寄確認信到新的 Email
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；沒有密碼時導到設定密碼頁，找不到使用者時為 404</returns>
        public async Task<IActionResult> OnPostChangeEmailAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                return RedirectToPage("./SetPassword");
            }

            if (!ModelState.IsValid)
            {
                await LoadAsync(user, cancellationToken);
                return Page();
            }

            var failedResult = await this.CheckCurrentPasswordAsync(_signInManager, user, Input.Password, _logger, cancellationToken);
            if (failedResult != null)
            {
                await LoadAsync(user, cancellationToken);
                return failedResult;
            }

            var email = await _userManager.GetEmailAsync(user);
            if (Input.NewEmail != email)
            {
                // 驗證碼要先轉成 Base64Url：ConfirmEmailChange 會用 Base64UrlDecode 還原，以前沒有轉，變更 Email 一定會失敗
                StatusMessage = await _accountEmails.SendEmailChangeConfirmationAsync(user, Input.NewEmail, cancellationToken)
                    ? "已寄出確認信，請到新的信箱點連結完成變更。"
                    : "Error 確認信寄送失敗，請稍後再試一次。";
                return RedirectToPage();
            }

            StatusMessage = "Email 沒有變更。";
            return RedirectToPage();
        }

        /// <summary>
        /// 重寄目前 Email 的驗證信
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；找不到使用者時為 404</returns>
        public async Task<IActionResult> OnPostSendVerificationEmailAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            // 重寄驗證信不使用表單的欄位，只看人機驗證的結果
            if (ModelState.GetValidationState(string.Empty) == ModelValidationState.Invalid)
            {
                await LoadAsync(user, cancellationToken);
                return Page();
            }

            StatusMessage = await _accountEmails.SendEmailConfirmationAsync(user, cancellationToken)
                ? "已寄出驗證信，請到信箱收信。"
                : "Error 驗證信寄送失敗，請稍後再試一次。";
            return RedirectToPage();
        }
    }
}