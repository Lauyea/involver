using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using DataAccess.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace Involver.Areas.Identity.Pages.Account
{
    [AllowAnonymous]
    public class ConfirmEmailChangeModel : PageModel
    {
        private readonly UserManager<InvolverUser> _userManager;
        private readonly SignInManager<InvolverUser> _signInManager;

        public ConfirmEmailChangeModel(UserManager<InvolverUser> userManager, SignInManager<InvolverUser> signInManager)
        {
            _userManager = userManager;
            _signInManager = signInManager;
        }

        [TempData]
        public string StatusMessage { get; set; }

        public async Task<IActionResult> OnGetAsync(string userId, string email, string code, CancellationToken cancellationToken = default)
        {
            if (userId == null || email == null || code == null)
            {
                return RedirectToPage("/Index");
            }

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                StatusMessage = "Error 找不到這個帳號，確認連結可能已失效。";
                return Page();
            }

            // 變更 Email 會更新 security stamp，所以要在變更前確認這個瀏覽器的登入狀態仍然有效
            var signedInUser = await _signInManager.ValidateSecurityStampAsync(User);

            IdentityResult result;
            try
            {
                code = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
                result = await _userManager.ChangeEmailAsync(user, email, code);
            }
            catch (FormatException)
            {
                // 網址被截斷或改過，驗證碼無法還原
                result = IdentityResult.Failed();
            }

            if (!result.Succeeded)
            {
                StatusMessage = "Error 確認連結已失效或不正確，請到帳號管理重新申請變更 Email。";
                return Page();
            }

            // 本站的用戶名與 Email 是分開的（Profiles.UserName 也要同步），變更 Email 不能改用戶名
            // 沒有登入、登入的是別的帳號，或登入狀態已經失效時，不續期
            if (signedInUser?.Id == user.Id)
            {
                await _signInManager.RefreshSignInAsync(user);
            }
            StatusMessage = "Email 已變更完成。";
            return Page();
        }
    }
}