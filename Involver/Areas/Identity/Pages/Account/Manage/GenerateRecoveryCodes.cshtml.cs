using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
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
    public class GenerateRecoveryCodesModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly ILogger<GenerateRecoveryCodesModel> _logger;

        public GenerateRecoveryCodesModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            ILogger<GenerateRecoveryCodesModel> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
        }

        /// <summary>
        /// 表單輸入
        /// </summary>
        [BindProperty]
        public InputModel Input { get; set; }

        /// <summary>
        /// 重新產生復原碼的表單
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
        public string[] RecoveryCodes { get; set; }

        [TempData]
        public string StatusMessage { get; set; }

        /// <summary>
        /// 顯示重新產生復原碼的確認頁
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

            var isTwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user);
            if (!isTwoFactorEnabled)
            {
                var userId = await _userManager.GetUserIdAsync(user);
                throw new InvalidOperationException($"Cannot generate recovery codes for user with ID '{userId}' because they do not have 2FA enabled.");
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                return RedirectToPage("./SetPassword");
            }

            return Page();
        }

        /// <summary>
        /// 確認目前的密碼後重新產生復原碼
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>復原碼頁；密碼不正確時留在原頁</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            var isTwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user);
            var userId = await _userManager.GetUserIdAsync(user);
            if (!isTwoFactorEnabled)
            {
                throw new InvalidOperationException($"Cannot generate recovery codes for user with ID '{userId}' as they do not have 2FA enabled.");
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                return RedirectToPage("./SetPassword");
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

            var recoveryCodes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
            RecoveryCodes = recoveryCodes.ToArray();

            _logger.LogInformation("User with ID '{UserId}' has generated new 2FA recovery codes.", userId);
            StatusMessage = "You have generated new recovery codes.";
            return RedirectToPage("./ShowRecoveryCodes");
        }
    }
}