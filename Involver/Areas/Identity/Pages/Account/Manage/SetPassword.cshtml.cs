using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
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
using Microsoft.AspNetCore.WebUtilities;

namespace Involver.Areas.Identity.Pages.Account.Manage
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [RequireRecaptcha("SetPassword", Handlers = ["SendLink"])]
    [EnableRateLimiting(RateLimitPolicies.AccountEmail)]
    public class SetPasswordModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly IAccountEmailService _accountEmails;

        public SetPasswordModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            IAccountEmailService accountEmails)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _accountEmails = accountEmails;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        [TempData]
        public string StatusMessage { get; set; }

        /// <summary>
        /// 設定密碼信是否剛寄出
        /// </summary>
        public bool IsLinkSent { get; private set; }

        /// <summary>
        /// 是否從信裡的有效連結打開，可以輸入新密碼；否則顯示寄信的按鈕
        /// </summary>
        public bool IsLinkValid { get; private set; }

        public class InputModel
        {
            [Required]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 6)]
            [DataType(DataType.Password)]
            [Display(Name = "新密碼")]
            public string NewPassword { get; set; }

            [DataType(DataType.Password)]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "確認新密碼")]
            [Compare("NewPassword", ErrorMessage = "新密碼與確認的密碼不一致。")]
            public string ConfirmPassword { get; set; }

            /// <summary>
            /// 信裡的驗證碼（Base64Url 編碼）
            /// </summary>
            public string Code { get; set; }
        }

        /// <summary>
        /// 顯示寄信的按鈕；從信裡的連結打開時，顯示設定密碼的表單
        /// </summary>
        /// <param name="code">信裡的驗證碼</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；已經有密碼時導到變更密碼頁，找不到使用者時為 404</returns>
        public async Task<IActionResult> OnGetAsync(string code = null, CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            var hasPassword = await _userManager.HasPasswordAsync(user);

            if (hasPassword)
            {
                return RedirectToPage("./ChangePassword");
            }

            if (code != null)
            {
                Input = new InputModel { Code = code };
                await CheckLinkAsync(user, cancellationToken);
            }

            return Page();
        }

        /// <summary>
        /// 寄出設定密碼信
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；已經有密碼時導到變更密碼頁，找不到使用者時為 404</returns>
        public async Task<IActionResult> OnPostSendLinkAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (await _userManager.HasPasswordAsync(user))
            {
                return RedirectToPage("./ChangePassword");
            }

            // 這個表單只有按鈕，不看密碼欄位的驗證，只看人機驗證的結果
            var isRecaptchaFailed = ModelState.GetValidationState(string.Empty) == ModelValidationState.Invalid;
            ModelState.Clear();
            if (isRecaptchaFailed)
            {
                ModelState.AddModelError(string.Empty, RequireRecaptchaAttribute.FailureMessage);
                return Page();
            }

            IsLinkSent = await _accountEmails.SendPasswordSetupAsync(user, cancellationToken);
            if (!IsLinkSent)
            {
                ModelState.AddModelError(string.Empty, "設定密碼的信寄送失敗，請稍後再試一次。");
            }

            return Page();
        }

        /// <summary>
        /// 從信裡的連結打開後設定密碼
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>變更密碼頁；連結無效或密碼不符合規則時留在原頁</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (!await CheckLinkAsync(user, cancellationToken) || !ModelState.IsValid)
            {
                return Page();
            }

            var addPasswordResult = await _userManager.AddPasswordAsync(user, Input.NewPassword);
            if (!addPasswordResult.Succeeded)
            {
                foreach (var error in addPasswordResult.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return Page();
            }

            await _signInManager.RefreshSignInAsync(user);
            StatusMessage = "密碼已設定，之後可以用用戶名與密碼登入。";

            return RedirectToPage("./ChangePassword");
        }

        /// <summary>
        /// 檢查信裡的驗證碼，結果放在 <see cref="IsLinkValid"/>。無效時只留下連結失效的說明
        /// </summary>
        /// <param name="user">登入的帳號</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>有效時為 true</returns>
        private async Task<bool> CheckLinkAsync(InvolverUser user, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(Input?.Code ?? string.Empty));
                IsLinkValid = await _userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, AccountEmailService.PasswordSetupPurpose, token);
            }
            catch (FormatException)
            {
                // 網址被截斷或改過，驗證碼無法還原
                IsLinkValid = false;
            }

            if (!IsLinkValid)
            {
                ModelState.Clear();
                ModelState.AddModelError(string.Empty, "連結已經失效，或不是這個帳號的連結，請重新寄信。");
            }

            return IsLinkValid;
        }
    }
}