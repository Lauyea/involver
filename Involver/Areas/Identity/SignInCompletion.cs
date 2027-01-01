#nullable enable

using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Common;
using Involver.Extensions;
using Involver.Services;
using Involver.Services.Profiles;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity;

/// <summary>
/// 登入成功之後的處理。密碼、外部登入、兩步驟驗證與復原碼登入都要呼叫，會員用哪一種方式登入結果都一樣
/// </summary>
public interface ISignInCompletion
{
    /// <summary>
    /// 補建缺少的 Profile、更新登入時間、完成每日登入任務、檢查成就，再導回登入前的頁面。
    /// 會員已經登入，其中一項失敗時只記錄，不會讓登入變成錯誤頁
    /// </summary>
    /// <param name="page">登入的頁面，用來放下一頁要顯示的訊息</param>
    /// <param name="user">登入的帳號</param>
    /// <param name="returnUrl">登入前的頁面。不是站內的網址時回首頁</param>
    /// <param name="cancellationToken">取消權杖；已經登入成功，呼叫端傳 <see cref="CancellationToken.None"/>，不因使用者離開而中斷</param>
    /// <returns>導回登入前的頁面；沒有 Profile 而且建立失敗時回首頁並說明</returns>
    Task<IActionResult> CompleteAsync(PageModel page, InvolverUser user, string? returnUrl, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫</param>
/// <param name="profileSetup">補建 Profile</param>
/// <param name="missionService">每日登入任務</param>
/// <param name="achievementService">成就</param>
/// <param name="logger">記錄失敗的項目</param>
public class SignInCompletion(
    ApplicationDbContext context,
    IProfileSetupService profileSetup,
    IMissionService missionService,
    IAchievementService achievementService,
    ILogger<SignInCompletion> logger) : ISignInCompletion
{
    /// <summary>
    /// Profile 建立失敗時的說明
    /// </summary>
    public const string ProfileMissingMessage = "錯誤：你已經登入，但個人資料還沒有建立完成，暫時不能留言、投票或創作。請登出後再登入一次；如果還是看到這個訊息，請聯絡我們。";

    private const string HomeUrl = "~/";

    /// <inheritdoc />
    public async Task<IActionResult> CompleteAsync(PageModel page, InvolverUser user, string? returnUrl, CancellationToken cancellationToken = default)
    {
        if (!await TryEnsureProfileAsync(user, cancellationToken))
        {
            // 沒有 Profile 時很多頁面打不開，回首頁才看得到說明
            page.TempData["StatusMessage"] = ProfileMissingMessage;
            return page.LocalRedirect(page.Url.Content(HomeUrl));
        }

        await context.TryFollowUpAsync(logger, "Login time", user.Id, token => context.Profiles
            .Where(p => p.ProfileID == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastTimeLogin, DateTime.Now), token), cancellationToken);

        // 每日登入任務：旗標與獎勵由任務服務原子更新
        await context.TryFollowUpAsync(logger, "DailyLogin mission", user.Id, async token =>
        {
            if (await missionService.CompleteAsync(user.Id, MissionType.DailyLogin, token))
            {
                page.TempData["StatusMessage"] = MissionMessages.Completed(MissionType.DailyLogin);
            }
        }, cancellationToken);

        // 年資、Beta、節日，以及排程章節到時間後才發表的創作成就
        await context.TryFollowUpAsync(logger, "Login achievements", user.Id, async token =>
        {
            var toasts = await achievementService.EvaluateAsync(user.Id, AchievementTriggers.Login, token);
            if (toasts.Count > 0)
            {
                page.TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }
        }, cancellationToken);

        // returnUrl 來自網址，只回到站內的頁面
        return page.LocalRedirect(page.Url.IsLocalUrl(returnUrl) ? returnUrl! : page.Url.Content(HomeUrl));
    }

    /// <summary>
    /// 帳號沒有 Profile 時補建（驗證 Email 時建立失敗的帳號）
    /// </summary>
    /// <param name="user">登入的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>建立失敗時為 false</returns>
    private async Task<bool> TryEnsureProfileAsync(InvolverUser user, CancellationToken cancellationToken)
    {
        // 沒有驗證 Email 的帳號只有開發用登入能進來，不建立 Profile，也不發註冊獎勵
        if (!user.EmailConfirmed)
        {
            return true;
        }

        var isReady = false;
        await context.TryFollowUpAsync(logger, "Profile setup", user.Id, async token =>
        {
            await profileSetup.EnsureProfileAsync(user, token);
            isReady = true;
        }, cancellationToken);
        return isReady;
    }
}
