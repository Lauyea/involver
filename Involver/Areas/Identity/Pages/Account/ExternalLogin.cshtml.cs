using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;
using Involver.Services;
using Involver.Services.Email;
using Involver.Services.Recaptcha;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Involver.Areas.Identity.Pages.Account
{
    [AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
    [AllowAnonymous]
    [RequireRecaptcha("ExternalLoginConfirmation", Handlers = ["Confirmation"])]
    [EnableRateLimiting(RateLimitPolicies.AccountEmail)]
    public class ExternalLoginModel : PageModel
    {
        private readonly SignInManager<InvolverUser> _signInManager;
        private readonly UserManager<InvolverUser> _userManager;
        private readonly IAccountEmailService _accountEmails;
        private readonly IUserAccountService _userAccountService;
        private readonly ISignInCompletion _signInCompletion;
        private readonly ILogger<ExternalLoginModel> _logger;
        private readonly IConfiguration _configuration;

        public ExternalLoginModel(
            SignInManager<InvolverUser> signInManager,
            UserManager<InvolverUser> userManager,
            ILogger<ExternalLoginModel> logger,
            IAccountEmailService accountEmails,
            IUserAccountService userAccountService,
            ISignInCompletion signInCompletion,
            IConfiguration configuration)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _logger = logger;
            _accountEmails = accountEmails;
            _userAccountService = userAccountService;
            _signInCompletion = signInCompletion;
            _configuration = configuration;
        }

        private const string ExternalLoginFailedMessage = "外部登入沒有完成，請再試一次。";

        [BindProperty]
        public InputModel Input { get; set; }

        public string LoginProvider { get; set; }

        public string ReturnUrl { get; set; }

        [TempData]
        public string ErrorMessage { get; set; }

        public class InputModel
        {
            [Required]
            [EmailAddress]
            [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
            public string Email { get; set; }
        }

        public IActionResult OnGetAsync()
        {
            return RedirectToPage("./Login");
        }

        public IActionResult OnPost(string provider, string returnUrl = null)
        {
            // Request a redirect to the external login provider.
            var redirectUrl = Url.Page("./ExternalLogin", pageHandler: "Callback", values: new { returnUrl });
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            return new ChallengeResult(provider, properties);
        }

        public async Task<IActionResult> OnGetCallbackAsync(string returnUrl = null, string remoteError = null, CancellationToken cancellationToken = default)
        {
            returnUrl = returnUrl ?? Url.Content("~/");
            if (remoteError != null)
            {
                // remoteError 來自網址，內容不顯示也不寫進 log
                _logger.LogInformation("The external login provider returned an error.");
                ErrorMessage = ExternalLoginFailedMessage;
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }
            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                ErrorMessage = ExternalLoginFailedMessage;
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            // Sign in the user with this external login provider if the user already has a login.
            // 會員有開兩步驟驗證時，外部登入也要輸入驗證碼（和密碼登入相同）；沒有開的直接登入
            var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: false);
            if (result.Succeeded)
            {
                // 不記錄外部服務提供的名稱，可能是真實姓名
                _logger.LogInformation("User logged in with {LoginProvider} provider.", info.LoginProvider);
                var user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
                return await _signInCompletion.CompleteAsync(this, user, returnUrl, CancellationToken.None);
            }
            if (result.RequiresTwoFactor)
            {
                return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl, RememberMe = false });
            }
            if (result.IsLockedOut)
            {
                return RedirectToPage("./Lockout");
            }
            if (result.IsNotAllowed)
            {
                // 已經用這個外部登入註冊過，只差 Email 驗證，不用再填一次註冊表單
                ErrorMessage = "這個帳號還沒有完成 Email 驗證。請點驗證信中的按鈕，或重新寄送驗證信。";
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }
            else
            {
                // 還沒有帳號：暫停註冊時不讓外部登入建立新帳號，已連結的帳號在上面已經登入
                if (!RegistrationSettings.IsOpen(_configuration))
                {
                    return RedirectToPage("./RegistrationClosed");
                }

                // If the user does not have an account, then ask the user to create an account.
                ReturnUrl = returnUrl;
                LoginProvider = info.LoginProvider;
                if (info.Principal.HasClaim(c => c.Type == ClaimTypes.Email))
                {
                    Input = new InputModel
                    {
                        Email = info.Principal.FindFirstValue(ClaimTypes.Email)
                    };
                }
                return Page();
            }
        }

        public async Task<IActionResult> OnPostConfirmationAsync(string returnUrl = null, CancellationToken cancellationToken = default)
        {
            returnUrl = returnUrl ?? Url.Content("~/");
            // Get the information about the user from the external login provider
            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                ErrorMessage = ExternalLoginFailedMessage;
                return RedirectToPage("./Login", new { ReturnUrl = returnUrl });
            }

            if (!RegistrationSettings.IsOpen(_configuration))
            {
                _logger.LogWarning(LogEventIds.RegistrationClosedRejected, "External registration rejected because registration is closed.");
                return RedirectToPage("./RegistrationClosed");
            }

            if (ModelState.IsValid)
            {
                // 使用者在這一頁不能改用戶名，所以撞名或太長時自動調整，不當成錯誤
                var userName = await _userAccountService.CreateUserNameFromEmailAsync(Input.Email, cancellationToken);
                if (UserAccountService.GetNewUserNameError(userName) != null)
                {
                    ModelState.AddModelError("Input.Email", $"用戶名取自 Email 的 @ 前面，「{UserAccountService.DeletedUserNamePrefix}」開頭的用戶名由系統保留。請改用其他 Email，或到註冊頁自己取用戶名。");
                    LoginProvider = info.LoginProvider;
                    ReturnUrl = returnUrl;
                    return Page();
                }

                // Google 已經驗證過、而且跟填寫的相同的 Email，直接視為已驗證，不用再寄驗證信
                var emailVerifiedByProvider = ExternalLoginClaims.IsVerifiedEmail(info.Principal, Input.Email);
                var user = new InvolverUser { UserName = userName, Email = Input.Email, EmailConfirmed = emailVerifiedByProvider, CreatedAt = DateTime.UtcNow };
                var result = await _userManager.CreateAsync(user);
                if (result.Succeeded)
                {
                    result = await _userManager.AddLoginAsync(user, info);
                    if (result.Succeeded)
                    {
                        _logger.LogInformation("User created an account using {Name} provider.", info.LoginProvider);

                        if (emailVerifiedByProvider)
                        {
                            // Profile 由登入後的處理建立
                            await _signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
                            return await _signInCompletion.CompleteAsync(this, user, returnUrl, CancellationToken.None);
                        }

                        // 還沒驗證 Email 不能登入（以前這裡會先登入，帳號卻沒有 Profile）
                        // 帳號已經建立，使用者中途離開也要把驗證信寄完，所以不跟著 request 取消
                        var emailSent = await _accountEmails.SendEmailConfirmationAsync(user, CancellationToken.None);
                        return RedirectToPage("./RegisterConfirmation", new { sendFailed = !emailSent });
                    }
                }

                var otherErrors = result.Errors.Where(e => e.Code != nameof(IdentityErrorDescriber.DuplicateEmail)).ToList();
                var isEmailTaken = otherErrors.Count < result.Errors.Count();
                if (isEmailTaken && emailVerifiedByProvider)
                {
                    // 外部登入服務已經確認 Email 是本人的，可以直接說明
                    ModelState.AddModelError("Input.Email", "這個 Email 已經有帳號。請先用原本的方式登入，再到帳號管理的「外部登入」連結；忘記密碼時可以先重設密碼。");
                }
                else if (isEmailTaken && otherErrors.Count == 0)
                {
                    // Email 已經有帳號：顯示和註冊成功相同的頁面，只在信裡告訴信箱的主人
                    var owner = await _userManager.FindByEmailAsync(Input.Email);
                    var noticeSent = owner == null || await _accountEmails.SendAlreadyRegisteredAsync(owner, CancellationToken.None);
                    return RedirectToPage("./RegisterConfirmation", new { sendFailed = !noticeSent });
                }
                else
                {
                    foreach (var error in otherErrors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
            }

            LoginProvider = info.LoginProvider;
            ReturnUrl = returnUrl;
            return Page();
        }
    }
}