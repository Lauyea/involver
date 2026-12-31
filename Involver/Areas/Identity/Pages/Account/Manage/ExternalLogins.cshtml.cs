using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;

namespace Involver.Areas.Identity.Pages.Account.Manage
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    public class ExternalLoginsModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly ILogger<ExternalLoginsModel> _logger;

        public ExternalLoginsModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            ILogger<ExternalLoginsModel> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
        }

        public IList<UserLoginInfo> CurrentLogins { get; set; }

        public IList<AuthenticationScheme> OtherLogins { get; set; }

        /// <summary>
        /// 帳號是否有密碼；沒有時要先設定密碼，才能連結或移除外部登入
        /// </summary>
        public bool HasPassword { get; private set; }

        /// <summary>
        /// 表單輸入
        /// </summary>
        [BindProperty]
        public InputModel Input { get; set; }

        /// <summary>
        /// 連結與移除外部登入的表單
        /// </summary>
        public class InputModel
        {
            /// <summary>
            /// 目前的密碼
            /// </summary>
            [Required]
            [DataType(DataType.Password)]
            [StringLength(Parameters.CurrentPasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "目前的密碼")]
            public string Password { get; set; }
        }

        [TempData]
        public string StatusMessage { get; set; }

        /// <summary>
        /// 顯示已連結與可以連結的外部登入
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
        /// 確認目前的密碼後移除外部登入
        /// </summary>
        /// <param name="loginProvider">外部登入的名稱</param>
        /// <param name="providerKey">外部帳號的 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>頁面；沒有密碼時導到設定密碼頁，找不到使用者時為 404</returns>
        public async Task<IActionResult> OnPostRemoveLoginAsync(string loginProvider, string providerKey, CancellationToken cancellationToken = default)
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

            var result = await _userManager.RemoveLoginAsync(user, loginProvider, providerKey);
            if (!result.Succeeded)
            {
                StatusMessage = "錯誤：外部登入沒有移除。";
                return RedirectToPage();
            }

            await _signInManager.RefreshSignInAsync(user);
            StatusMessage = "外部登入已移除。";
            return RedirectToPage();
        }

        /// <summary>
        /// 確認目前的密碼後，到外部登入的網站連結帳號
        /// </summary>
        /// <param name="provider">外部登入的名稱</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>轉到外部登入的網站；密碼不正確時留在原頁，沒有密碼時導到設定密碼頁</returns>
        public async Task<IActionResult> OnPostLinkLoginAsync(string provider, CancellationToken cancellationToken = default)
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

            // Clear the existing external cookie to ensure a clean login process
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            // Request a redirect to the external login provider to link a login for the current user
            // 帶上帳號 ID：回來時（LinkLoginCallback）只接受從這裡送出的連結，所以密碼只要在這裡檢查
            var redirectUrl = Url.Page("./ExternalLogins", pageHandler: "LinkLoginCallback");
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl, _userManager.GetUserId(User));
            return new ChallengeResult(provider, properties);
        }

        public async Task<IActionResult> OnGetLinkLoginCallbackAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            var info = await _signInManager.GetExternalLoginInfoAsync(await _userManager.GetUserIdAsync(user));
            if (info == null)
            {
                throw new InvalidOperationException($"Unexpected error occurred loading external login info for user with ID '{user.Id}'.");
            }

            var result = await _userManager.AddLoginAsync(user, info);
            if (!result.Succeeded)
            {
                StatusMessage = "錯誤：沒有連結外部登入。一個外部帳號只能連結一個 Involver 帳號。";
                return RedirectToPage();
            }

            // Clear the existing external cookie to ensure a clean login process
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            StatusMessage = "外部登入已連結。";
            return RedirectToPage();
        }

        /// <summary>
        /// 讀出頁面要顯示的外部登入
        /// </summary>
        /// <param name="user">登入的帳號</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task LoadAsync(InvolverUser user, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CurrentLogins = await _userManager.GetLoginsAsync(user);
            OtherLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync())
                .Where(auth => CurrentLogins.All(ul => auth.Name != ul.LoginProvider))
                .ToList();
            HasPassword = await _userManager.HasPasswordAsync(user);
        }
    }
}