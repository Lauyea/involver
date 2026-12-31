using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace Involver.Areas.Identity.Pages.Account
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [AllowAnonymous]
    public class ResetPasswordModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly ApplicationDbContext _context;

        public ResetPasswordModel(UserManager<InvolverUser> userManager, ApplicationDbContext context)
        {
            _userManager = userManager;
            _context = context;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public class InputModel
        {
            [Required]
            [EmailAddress]
            [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            public string Email { get; set; }

            [Required]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 6)]
            [DataType(DataType.Password)]
            public string Password { get; set; }

            [DataType(DataType.Password)]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "確認密碼")]
            [Compare("Password", ErrorMessage = "密碼與確認密碼不一致。")]
            public string ConfirmPassword { get; set; }

            public string Code { get; set; }
        }

        public IActionResult OnGet(string code = null)
        {
            if (code == null)
            {
                return BadRequest("A code must be supplied for password reset.");
            }
            else
            {
                Input = new InputModel
                {
                    Code = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code))
                };
                return Page();
            }
        }

        /// <summary>
        /// 重設密碼，並解除帳號連結的外部登入：能收到信的人重新取得帳號，之前加入的登入方式都要重新連結
        /// </summary>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>完成頁；連結無效或密碼不符合規則時留在原頁</returns>
        public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken = default)
        {
            if (!ModelState.IsValid)
            {
                return Page();
            }

            var user = await _userManager.FindByEmailAsync(Input.Email);
            if (user == null)
            {
                // 找不到帳號時，和連結無效顯示相同的錯誤
                ModelState.AddModelError(string.Empty, _userManager.ErrorDescriber.InvalidToken().Description);
                return Page();
            }

            // UserManager 與 _context 是同一個 DbContext，密碼與外部登入在同一個交易內更新
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            var result = await _userManager.ResetPasswordAsync(user, Input.Code, Input.Password);
            if (result.Succeeded)
            {
                result = await RemoveExternalLoginsAsync(user, cancellationToken);
            }

            if (result.Succeeded)
            {
                await transaction.CommitAsync(cancellationToken);
                return RedirectToPage("./ResetPasswordConfirmation");
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return Page();
        }

        /// <summary>
        /// 解除帳號連結的所有外部登入
        /// </summary>
        /// <param name="user">帳號</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>全部解除時為成功；任何一個失敗時為那個錯誤</returns>
        private async Task<IdentityResult> RemoveExternalLoginsAsync(InvolverUser user, CancellationToken cancellationToken)
        {
            foreach (var login in await _userManager.GetLoginsAsync(user))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await _userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
                if (!result.Succeeded)
                {
                    return result;
                }
            }

            return IdentityResult.Success;
        }
    }
}