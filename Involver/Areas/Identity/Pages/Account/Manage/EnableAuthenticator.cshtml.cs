using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;

namespace Involver.Areas.Identity.Pages.Account.Manage
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    public class EnableAuthenticatorModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly ILogger<EnableAuthenticatorModel> _logger;
        private readonly UrlEncoder _urlEncoder;

        private const string AuthenticatorUriFormat = "otpauth://totp/{0}:{1}?secret={2}&issuer={0}&digits=6";

        /// <summary>
        /// <see cref="InputModel.ConfirmationToken"/> 的用途名稱
        /// </summary>
        private const string ConfirmationTokenPurpose = "ShowAuthenticatorKey";

        public EnableAuthenticatorModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            ILogger<EnableAuthenticatorModel> logger,
            UrlEncoder urlEncoder)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
            _urlEncoder = urlEncoder;
        }

        /// <summary>
        /// 金鑰；輸入目前的密碼之前是 null，頁面只顯示輸入密碼的表單
        /// </summary>
        public string SharedKey { get; set; }

        public string AuthenticatorUri { get; set; }

        [TempData]
        public string[] RecoveryCodes { get; set; }

        [TempData]
        public string StatusMessage { get; set; }

        [BindProperty]
        public InputModel Input { get; set; }

        /// <summary>
        /// 輸入密碼與輸入驗證碼兩個步驟的表單，每個步驟只送出自己的欄位
        /// </summary>
        public class InputModel
        {
            /// <summary>
            /// 目前的密碼（第一步）
            /// </summary>
            [DataType(DataType.Password)]
            [StringLength(Parameters.CurrentPasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "目前的密碼")]
            public string Password { get; set; }

            /// <summary>
            /// 已經輸入過密碼的證明（第二步）。綁定帳號與 security stamp，驗證碼輸入錯誤時不用再輸入密碼
            /// </summary>
            public string ConfirmationToken { get; set; }

            /// <summary>
            /// 驗證器 App 的驗證碼（第二步）
            /// </summary>
            [StringLength(7, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 6)]
            [DataType(DataType.Text)]
            [Display(Name = "Verification Code")]
            public string Code { get; set; }
        }

        /// <summary>
        /// 顯示輸入密碼的表單
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；沒有密碼時導到設定密碼頁，找不到使用者時為 404</returns>
        public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken = default)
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

            return Page();
        }

        /// <summary>
        /// 第一步：確認目前的密碼後顯示金鑰
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；密碼不正確時不顯示金鑰</returns>
        public async Task<IActionResult> OnPostShowKeyAsync(CancellationToken cancellationToken = default)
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

            if (string.IsNullOrEmpty(Input?.Password))
            {
                ModelState.AddModelError("Input.Password", "請輸入目前的密碼。");
            }

            if (!ModelState.IsValid)
            {
                return Page();
            }

            var failedResult = await this.CheckCurrentPasswordAsync(_signInManager, user, Input.Password, _logger, cancellationToken);
            if (failedResult != null)
            {
                return failedResult;
            }

            await LoadSharedKeyAndQrCodeUriAsync(user, cancellationToken);

            return Page();
        }

        /// <summary>
        /// 第二步：驗證碼正確時開啟兩步驟驗證
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>復原碼或兩步驟驗證頁；沒有輸入過密碼時回到第一步</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            if (string.IsNullOrEmpty(Input?.ConfirmationToken)
                || !await _userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, ConfirmationTokenPurpose, Input.ConfirmationToken))
            {
                // 沒有證明，或帳號在這段時間變更過：回到第一步，不顯示金鑰
                ModelState.Clear();
                ModelState.AddModelError(string.Empty, "請重新輸入目前的密碼。");
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Input.Code))
            {
                ModelState.AddModelError("Input.Code", "請輸入驗證碼。");
            }

            if (!ModelState.IsValid)
            {
                await LoadSharedKeyAndQrCodeUriAsync(user, cancellationToken);
                return Page();
            }

            // Strip spaces and hypens
            var verificationCode = Input.Code.Replace(" ", string.Empty).Replace("-", string.Empty);

            var is2faTokenValid = await _userManager.VerifyTwoFactorTokenAsync(
                user, _userManager.Options.Tokens.AuthenticatorTokenProvider, verificationCode);

            if (!is2faTokenValid)
            {
                ModelState.AddModelError("Input.Code", "Verification code is invalid.");
                await LoadSharedKeyAndQrCodeUriAsync(user, cancellationToken);
                return Page();
            }

            await _userManager.SetTwoFactorEnabledAsync(user, true);
            // 開啟兩步驟驗證會更新 security stamp，這個瀏覽器要續期，下一頁才看得到復原碼
            await _signInManager.RefreshSignInAsync(user);
            var userId = await _userManager.GetUserIdAsync(user);
            _logger.LogInformation("User with ID '{UserId}' has enabled 2FA with an authenticator app.", userId);

            StatusMessage = "Your authenticator app has been verified.";

            if (await _userManager.CountRecoveryCodesAsync(user) == 0)
            {
                var recoveryCodes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
                RecoveryCodes = recoveryCodes.ToArray();
                return RedirectToPage("./ShowRecoveryCodes");
            }
            else
            {
                return RedirectToPage("./TwoFactorAuthentication");
            }
        }

        private async Task LoadSharedKeyAndQrCodeUriAsync(InvolverUser user, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Load the authenticator key & QR code URI to display on the form
            var unformattedKey = await _userManager.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(unformattedKey))
            {
                await _userManager.ResetAuthenticatorKeyAsync(user);
                // 產生金鑰會更新 security stamp，這個瀏覽器要續期，才能接著送出驗證碼
                await _signInManager.RefreshSignInAsync(user);
                unformattedKey = await _userManager.GetAuthenticatorKeyAsync(user);
            }

            SharedKey = FormatKey(unformattedKey);

            // 產生金鑰會更新 security stamp，所以證明要在讀完金鑰之後才產生；ModelState 的舊值要先移除，頁面才會用新的
            ModelState.Remove("Input.ConfirmationToken");
            Input = new InputModel
            {
                Code = Input?.Code,
                ConfirmationToken = await _userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, ConfirmationTokenPurpose),
            };

            var email = await _userManager.GetEmailAsync(user);
            AuthenticatorUri = GenerateQrCodeUri(email, unformattedKey);
        }

        private string FormatKey(string unformattedKey)
        {
            var result = new StringBuilder();
            int currentPosition = 0;
            while (currentPosition + 4 < unformattedKey.Length)
            {
                result.Append(unformattedKey.Substring(currentPosition, 4)).Append(" ");
                currentPosition += 4;
            }
            if (currentPosition < unformattedKey.Length)
            {
                result.Append(unformattedKey.Substring(currentPosition));
            }

            return result.ToString().ToLowerInvariant();
        }

        private string GenerateQrCodeUri(string email, string unformattedKey)
        {
            return string.Format(
                AuthenticatorUriFormat,
                _urlEncoder.Encode("Involver"),
                _urlEncoder.Encode(email),
                unformattedKey);
        }
    }
}