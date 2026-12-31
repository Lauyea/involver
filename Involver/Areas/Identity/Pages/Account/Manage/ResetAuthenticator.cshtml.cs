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
    public class ResetAuthenticatorModel : PageModel
    {
        readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;
        readonly ILogger<ResetAuthenticatorModel> _logger;

        public ResetAuthenticatorModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            ILogger<ResetAuthenticatorModel> logger)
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

        [TempData]
        public string StatusMessage { get; set; }

        /// <summary>
        /// 重設驗證器的表單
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

        /// <summary>
        /// 顯示重設驗證器的確認頁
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
        /// 確認目前的密碼後重設驗證器
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>設定驗證器頁；密碼不正確時留在原頁</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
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
                return Page();
            }

            var failedResult = await this.CheckCurrentPasswordAsync(_signInManager, user, Input.Password, _logger, cancellationToken);
            if (failedResult != null)
            {
                return failedResult;
            }

            await _userManager.SetTwoFactorEnabledAsync(user, false);
            await _userManager.ResetAuthenticatorKeyAsync(user);
            _logger.LogInformation("User with ID '{UserId}' has reset their authentication app key.", user.Id);

            await _signInManager.RefreshSignInAsync(user);
            StatusMessage = "Your authenticator app key has been reset, you will need to configure your authenticator app using the new key.";

            return RedirectToPage("./EnableAuthenticator");
        }
    }
}