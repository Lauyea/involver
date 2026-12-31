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
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Recaptcha;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Involver.Areas.Identity.Pages.Account
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [AllowAnonymous]
    [RequireRecaptcha("Register")]
    [EnableRateLimiting(RateLimitPolicies.AccountEmail)]
    public class RegisterModel : PageModel
    {
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly UserManager<InvolverUser> _userManager;
        private readonly ILogger<RegisterModel> _logger;
        private readonly IAccountEmailService _accountEmails;
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;

        public RegisterModel(
            UserManager<InvolverUser> userManager,
            SignInManager<InvolverUser> signInManager,
            ILogger<RegisterModel> logger,
            ApplicationDbContext context,
            IAccountEmailService accountEmails,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
            _context = context;
            _accountEmails = accountEmails;
            _configuration = configuration;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public string ReturnUrl { get; set; }

        public IList<AuthenticationScheme> ExternalLogins { get; set; }

        public class InputModel
        {
            [Required]
            [StringLength(Parameters.UserNameLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [DataType(DataType.Text)]
            [Display(Name = "用戶名")]
            public string UserName { get; set; }

            [Required]
            [EmailAddress]
            [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "電子郵件")]
            public string Email { get; set; }

            [Required]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 6)]
            [DataType(DataType.Password, ErrorMessage = "必須包含英文大小寫與特殊符號以及數字")]
            [Display(Name = "密碼")]
            public string Password { get; set; }

            [DataType(DataType.Password, ErrorMessage = "必須包含英文大小寫與特殊符號以及數字")]
            [StringLength(Parameters.PasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            [Display(Name = "確認密碼")]
            [Compare("Password", ErrorMessage = "密碼與確認密碼並不一致")]
            public string ConfirmPassword { get; set; }
        }

        public async Task<IActionResult> OnGetAsync(string returnUrl = null)
        {
            if (!RegistrationSettings.IsOpen(_configuration))
            {
                return RedirectToPage("./RegistrationClosed");
            }

            ReturnUrl = returnUrl;
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null, CancellationToken cancellationToken = default)
        {
            // 暫停註冊時，直接送出 POST（例如機器人）也不能建立帳號或寄信
            if (!RegistrationSettings.IsOpen(_configuration))
            {
                _logger.LogWarning(LogEventIds.RegistrationClosedRejected, "Registration rejected because registration is closed.");
                return RedirectToPage("./RegistrationClosed");
            }

            returnUrl = returnUrl ?? Url.Content("~/");
            ExternalLogins = (await _signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
            if (ModelState.IsValid)
            {
                if (UserAccountService.IsReservedUserName(Input.UserName))
                {
                    ModelState.AddModelError("Input.UserName", UserAccountService.ReservedUserNameMessage);
                    return Page();
                }

                var user = new InvolverUser { UserName = Input.UserName, Email = Input.Email, CreatedAt = DateTime.UtcNow };
                //設定每個用戶獨立郵件地址
                _userManager.Options.User.RequireUniqueEmail = true;
                DataAccess.Models.Profile profile = await _context.Profiles.Where(p => p.UserName == user.UserName).FirstOrDefaultAsync(cancellationToken);
                if (profile != null)
                {
                    ModelState.AddModelError("Input.UserName", "已經有同樣的用戶名");
                    return Page();
                }
                var result = await _userManager.CreateAsync(user, Input.Password);
                if (result.Succeeded)
                {
                    _logger.LogInformation("User created a new account with password.");

                    // 帳號已經建立，使用者中途離開也要把驗證信寄完，所以不跟著 request 取消
                    var emailSent = await _accountEmails.SendEmailConfirmationAsync(user, CancellationToken.None);

                    if (_userManager.Options.SignIn.RequireConfirmedAccount)
                    {
                        return RedirectToPage("RegisterConfirmation", new { sendFailed = !emailSent });
                    }
                    else
                    {
                        await _signInManager.SignInAsync(user, isPersistent: false);
                        return LocalRedirect(returnUrl);
                    }
                }

                var otherErrors = result.Errors.Where(e => e.Code != nameof(IdentityErrorDescriber.DuplicateEmail)).ToList();
                if (otherErrors.Count == 0)
                {
                    // Email 已經有帳號：顯示和註冊成功相同的頁面，只在信裡告訴信箱的主人
                    var owner = await _userManager.FindByEmailAsync(Input.Email);
                    var noticeSent = owner == null || await _accountEmails.SendAlreadyRegisteredAsync(owner, CancellationToken.None);
                    return RedirectToPage("RegisterConfirmation", new { sendFailed = !noticeSent });
                }

                foreach (var error in otherErrors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
            }

            // If we got this far, something failed, redisplay form
            return Page();
        }
    }
}