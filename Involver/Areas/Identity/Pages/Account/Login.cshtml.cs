using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Extensions;
using Involver.Services;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace Involver.Areas.Identity.Pages.Account;

[AllowBannedMember("帳號安全：登入、密碼、Email 與兩步驟驗證，申訴時也要能收到信")]
[AllowAnonymous]
public class LoginModel(SignInManager<InvolverUser> signInManager,
    ILogger<LoginModel> logger,
    ApplicationDbContext context,
    IAchievementService achievementService,
    IMissionService missionService,
    IWebHostEnvironment environment) : PageModel
{
    /// <summary>
    /// 是否為開發環境；只有開發環境才會顯示並接受「以使用者 ID 登入」。
    /// </summary>
    public bool IsDevelopment => environment.IsDevelopment();
    [BindProperty]
    public InputModel Input { get; set; }

    public IList<AuthenticationScheme> ExternalLogins { get; set; }

    public string ReturnUrl { get; set; }

    [TempData]
    public string ErrorMessage { get; set; }

    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 帳號還沒驗證 Email，登入被擋下時顯示「重寄驗證信」的連結。
    /// </summary>
    public bool ShowResendConfirmation { get; private set; }

    public class InputModel
    {
        [Required]
        [StringLength(Parameters.AccountLookupMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
        [Display(Name = "用戶名")]
        [DataType(DataType.Text)]
        public string Username { get; set; }

        [Required]
        [StringLength(Parameters.CurrentPasswordMaxLength, ErrorMessage = "{0} 最多 {1} 個字元")]
        [Display(Name = "密碼")]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        [Display(Name = "記住我？")]
        public bool RememberMe { get; set; }
    }

    /// <summary>
    /// 顯示登入表單
    /// </summary>
    /// <param name="returnUrl">登入後導回的網址</param>
    /// <param name="notice">被登出並導回這一頁的原因；沒有時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>登入頁；已經登入時導回原頁</returns>
    public async Task<IActionResult> OnGetAsync(string returnUrl = null, LoginNotice? notice = null, CancellationToken cancellationToken = default)
    {
        // 已登入者不需再看到登入表單，直接導回原頁（或首頁）
        if (signInManager.IsSignedIn(User))
        {
            return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/"));
        }

        if (!string.IsNullOrEmpty(ErrorMessage))
        {
            ModelState.AddModelError(string.Empty, ErrorMessage);
        }

        var noticeMessage = GetNoticeMessage(notice);
        if (noticeMessage != null)
        {
            ModelState.AddModelError(string.Empty, noticeMessage);
        }

        returnUrl ??= Url.Content("~/");

        // Clear the existing external cookie to ensure a clean login process
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        ExternalLogins = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();

        ReturnUrl = returnUrl;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string returnUrl = null, CancellationToken cancellationToken = default)
    {
        returnUrl ??= Url.Content("~/");

        if (ModelState.IsValid)
        {
            // 密碼錯誤會累計失敗次數，達到 Program.cs 設定的上限時暫時鎖定帳號
            var result = await signInManager.PasswordSignInAsync(Input.Username, Input.Password, Input.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                logger.LogInformation("User logged in.");
                // 已經登入成功，登入時間、每日任務與成就不因使用者離開而中斷
                await UpdateProfileOnLoginAsync(Input.Username, CancellationToken.None);
                return LocalRedirect(returnUrl);
            }
            if (result.RequiresTwoFactor)
            {
                return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl, Input.RememberMe });
            }
            if (result.IsNotAllowed)
            {
                // RequireConfirmedAccount：還沒驗證 Email 的帳號不能登入。Identity 在檢查密碼之前就回傳 IsNotAllowed，
                // 所以要自己檢查，密碼正確才說明還沒驗證
                result = await CheckUnconfirmedAccountAsync(Input.Username, Input.Password, cancellationToken);
            }
            if (result.IsNotAllowed)
            {
                ModelState.AddModelError(string.Empty, "這個帳號還沒有完成 Email 驗證。請點驗證信中的按鈕，或重新寄送驗證信。");
                ShowResendConfirmation = true;
                ExternalLogins = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
                return Page();
            }
            else
            {
                // 不記錄輸入的帳號，只用來在 Azure Monitor 偵測失敗次數暴增
                if (result.IsLockedOut)
                {
                    logger.LogWarning(LogEventIds.AccountLockedOut, "User account locked out.");
                }
                else
                {
                    logger.LogInformation(LogEventIds.LoginFailed, "Login failed: invalid username or password.");
                }

                // 鎖定時不轉到 Lockout 頁：不論帳號存不存在、有沒有鎖定，都顯示同一段說明
                ModelState.AddModelError(string.Empty, GetLoginFailedMessage());
                ExternalLogins = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
                return Page();
            }
        }

        // If we got this far, something failed, redisplay form
        ExternalLogins = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
        return Page();
    }

    /// <summary>
    /// 被登出的原因說明
    /// </summary>
    /// <param name="notice">原因</param>
    /// <returns>給使用者看的說明；沒有原因時為 null</returns>
    private string GetNoticeMessage(LoginNotice? notice) => notice switch
    {
        LoginNotice.SignInExpired => "登入狀態已經失效，請重新登入。",
        LoginNotice.LockedOut => $"帳號目前鎖定中，已經登出。{signInManager.Options.Lockout.ToRuleDescription()}",
        _ => null
    };

    /// <summary>
    /// 登入失敗的說明，包含鎖定的規則。次數與時間取自 Program.cs 的 Identity 設定
    /// </summary>
    /// <returns>給使用者看的說明</returns>
    private string GetLoginFailedMessage()
    {
        return $"用戶名或密碼不正確。{signInManager.Options.Lockout.ToRuleDescription()}";
    }

    /// <summary>
    /// 檢查還沒驗證 Email 的帳號密碼是否正確，失敗次數與鎖定的規則和一般登入相同
    /// </summary>
    /// <param name="userName">輸入的用戶名</param>
    /// <param name="password">輸入的密碼</param>
    /// <param name="cancellationToken">取消權杖。只在開始前檢查，<see cref="UserManager{TUser}"/> 的方法不接受參數</param>
    /// <returns>密碼正確時為 <see cref="SignInResult.NotAllowed"/>；錯誤或鎖定中時為一般的登入失敗</returns>
    private async Task<SignInResult> CheckUnconfirmedAccountAsync(string userName, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var userManager = signInManager.UserManager;
        var user = await userManager.FindByNameAsync(userName);
        if (user == null)
        {
            return SignInResult.Failed;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return SignInResult.LockedOut;
        }

        if (await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.ResetAccessFailedCountAsync(user);
            return SignInResult.NotAllowed;
        }

        await userManager.AccessFailedAsync(user);
        return await userManager.IsLockedOutAsync(user)
            ? SignInResult.LockedOut
            : SignInResult.Failed;
    }

    /// <summary>
    /// 僅限開發環境：以使用者 ID（UUID）直接登入，不需密碼，方便本機測試。
    /// 非開發環境一律回傳 404。
    /// </summary>
    /// <param name="devUserId">要登入的使用者 ID。</param>
    /// <param name="returnUrl">登入後導回的網址。</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostDevLoginAsync([FromForm] string devUserId, string returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (!IsDevelopment)
        {
            return NotFound();
        }

        returnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");

        // 這個 handler 不使用帳密欄位，避免其驗證錯誤混入
        ModelState.Clear();

        InvolverUser user = Guid.TryParse(devUserId?.Trim(), out Guid userGuid)
            ? await signInManager.UserManager.FindByIdAsync(userGuid.ToString())
            : null;

        if (user == null)
        {
            ModelState.AddModelError(string.Empty, "[DEV] 找不到此使用者 ID。");
            ExternalLogins = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
            ReturnUrl = returnUrl;
            return Page();
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        logger.LogWarning("[DEV] User {UserId} logged in by ID without password.", user.Id);
        await UpdateProfileOnLoginAsync(user.UserName, CancellationToken.None);
        return LocalRedirect(returnUrl);
    }

    /// <summary>
    /// 登入成功後更新登入時間，並檢查每日登入任務與成就
    /// </summary>
    /// <param name="userName">登入的用戶名</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task UpdateProfileOnLoginAsync(string userName, CancellationToken cancellationToken)
    {
        DataAccess.Models.Profile userProfile = await context
                                .Profiles
                                .Where(p => p.UserName == userName)
                                .Include(p => p.Achievements)
                                .Include(p => p.Missions)
                                .FirstOrDefaultAsync(cancellationToken);

        if (userProfile != null)
        {
            //確認成就表的存在，若無則建一個給Profile
            userProfile.Achievements ??= [];

            userProfile.LastTimeLogin = DateTime.Now;//登入時間
            // 每日登入任務：旗標與獎勵由任務服務原子更新
            if (await missionService.CompleteAsync(userProfile.ProfileID, MissionType.DailyLogin, cancellationToken))
            {
                StatusMessage = MissionMessages.Completed(MissionType.DailyLogin);
            }

            // 年資、Beta、節日，以及排程章節到時間後才發表的創作成就
            List<Toast> toasts = await achievementService.EvaluateAsync(userProfile.ProfileID, AchievementTriggers.Login, cancellationToken);

            // 沒有解鎖成就時不會順便存檔，登入時間要自己存
            await context.SaveChangesAsync(cancellationToken);

            if (toasts.Count > 0)
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }
        }
    }
}