using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.StatisticalData;

using Involver.Common;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Involvings;

[AllowAnonymous]
public class InvolveCreatorModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICoinService coinService,
IConfiguration configuration) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Involving Involving { get; set; }
    public Profile Profile { get; set; }
    public string ProfileID { get; set; }
    public string UserID { get; set; }
    public Profile Involver { get; set; }

    /// <summary>
    /// 登入者就是這位創作者。Involve 是讀者對創作者的支持，不能 Involve 自己
    /// </summary>
    public bool IsSelf => UserID != null && UserID == Profile?.ProfileID;

    /// <summary>
    /// 不能 Involve 的原因；可以時為 null
    /// </summary>
    public InvolveRefusal? Refusal => InvolveRefusals.Find(IsSelf, Profile);

    /// <summary>
    /// 是否開放新的每月 Involve，見 <see cref="MonthlyInvolve"/>
    /// </summary>
    public bool IsMonthlyEnabled => MonthlyInvolve.IsEnabled(configuration);

    /// <summary>
    /// 登入者已經設定每月 Involve
    /// </summary>
    public bool HasMonthlyInvolve { get; private set; }

    private async Task LoadAsync(string id, CancellationToken cancellationToken)
    {
        UserID = UserManager.GetUserId(User);
        Profile = await Context.Profiles
            .Where(p => p.ProfileID == id)
            .FirstOrDefaultAsync(cancellationToken);
        Involver = await Context.Profiles
            .Where(p => p.ProfileID == UserID)
            .FirstOrDefaultAsync(cancellationToken);
        HasMonthlyInvolve = await Context.Follows
            .AnyAsync(f => f.ProfileID == id && f.FollowerID == UserID && (f.ProfileMonthlyInvolver || f.NovelMonthlyInvolver), cancellationToken);
    }

    /// <summary>
    /// In 幣是直接以 SQL 更新，追蹤中的實體仍是舊值，重新載入後頁面與成就計算才會拿到最新的餘額
    /// </summary>
    private async Task ReloadAfterCoinsChangedAsync()
    {
        await Context.Entry(Involver).ReloadAsync();
        await Context.Entry(Profile).ReloadAsync();
    }

    /// <summary>
    /// 是不是這位創作者的每月贊助者。舊資料把創作者的每月贊助記在 <see cref="Follow.NovelMonthlyInvolver"/>，
    /// 也要算，否則會重複扣款，也無法取消
    /// </summary>
    /// <param name="follow">對創作者的追蹤紀錄</param>
    /// <returns>是每月贊助者時為 true</returns>
    private static bool IsMonthlyInvolver(Follow follow) => follow.ProfileMonthlyInvolver || follow.NovelMonthlyInvolver;

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        ProfileID = id;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        return Profile != null ? Page() : NotFound();
    }

    /// <summary>
    /// 單次贊助創作者
    /// </summary>
    /// <param name="id">被贊助創作者的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostSingleInvolveAsync(string id, CancellationToken cancellationToken)
    {
        ProfileID = id;
        await LoadAsync(ProfileID, cancellationToken);

        if (UserID == null)
        {
            return Challenge();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (Profile == null)
        {
            return NotFound();
        }

        // 頁面會說明原因，不顯示 Involve 的表單
        if (Refusal != null)
        {
            return Page();
        }

        await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);

        var spendInfo = new CoinTransactionInfo(CoinTransactionType.InvolveCreator, CounterpartyProfileId: ProfileID);
        if (!await coinService.TrySpendAsync(UserID, Involving.Value, spendInfo, cancellationToken: cancellationToken))
        {
            ModelState.AddModelError(Involving.Value.ToString(), "帳戶餘額不足");
            return Page();
        }
        await coinService.AddCreatorIncomeAsync(
            ProfileID,
            Involving.Value * Parameters.DirectInvolveShareRatio,
            spendInfo with { Type = CoinTransactionType.RevenueShare, CounterpartyProfileId = UserID, Note = "創作者直接贊助分潤" }, cancellationToken);

        Involving existingInvolving = await Context.Involvings
            .Where(i => i.ProfileID == ProfileID)
            .Where(i => i.InvolverID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingInvolving != null)
        {
            existingInvolving.Value = Involving.Value;
            existingInvolving.MonthlyValue += Involving.Value;
            existingInvolving.TotalValue += Involving.Value;
            existingInvolving.LastTime = DateTime.Now;
        }
        else
        {
            Involving newInvolving = new Involving()
            {
                Value = Involving.Value,
                MonthlyValue = Involving.Value,
                TotalValue = Involving.Value,
                LastTime = DateTime.Now,
                InvolverID = UserID,
                ProfileID = ProfileID
            };
            Context.Involvings.Add(newInvolving);
        }
        await Context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await ReloadAfterCoinsChangedAsync();
        StatusMessage = $"Involve成功，總共{Involving.Value:0.##} In幣，感謝以實體行動鼓勵創作";

        var toasts = await AchievementService.EvaluateAsync(
            Involver.ProfileID,
            [.. AchievementTriggers.Sponsored, AchievementMetric.CreatorsFollowed, AchievementMetric.NovelsFollowed], cancellationToken);

        // 收到贊助的作者也有成就；通知不顯示給贊助者
        await AchievementService.EvaluateAsync(ProfileID, [AchievementMetric.SponsorshipsReceived, AchievementMetric.Followers], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        // 成功後轉址，重新整理頁面才不會再送出一次表單、再扣一次款
        return RedirectToPage(new { id = ProfileID });
    }

    /// <summary>
    /// 每月贊助創作者
    /// </summary>
    /// <param name="id">被贊助創作者的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostMonthlyInvolveAsync(string id, CancellationToken cancellationToken)
    {
        ProfileID = id;
        int involveValue = 150;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        if (Profile == null)
        {
            return NotFound();
        }

        // 頁面會說明原因，不顯示 Involve 的表單
        if (Refusal != null)
        {
            return Page();
        }

        if (!IsMonthlyEnabled)
        {
            StatusMessage = MonthlyInvolve.ClosedMessage;
            return Page();
        }

        await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);

        // 先扣款：扣款會鎖住付款人的資料列直到交易結束，之後讀到的 Follow 才不會因重複送出而重複扣款
        var spendInfo = new CoinTransactionInfo(CoinTransactionType.MonthlyInvolveCreator, CounterpartyProfileId: ProfileID);
        if (!await coinService.TrySpendAsync(UserID, involveValue, spendInfo, cancellationToken: cancellationToken))
        {
            StatusMessage = "Error: 帳戶餘額不足";
            return Page();
        }

        Follow existingFollow = await Context.Follows
            .Where(f => f.ProfileID == ProfileID)
            .Where(f => f.FollowerID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingFollow == null)
        {
            Follow newFollow = new Follow
            {
                FollowerID = UserID,
                ProfileMonthlyInvolver = true,
                UpdateTime = DateTime.Now,
                ProfileID = ProfileID
            };
            Context.Follows.Add(newFollow);
        }
        else
        {
            if (IsMonthlyInvolver(existingFollow))
            {
                // 交易沒有提交，剛才的扣款會一併還原
                StatusMessage = "已經Involve過了，如要繼續Involve，可以使用直接Involve的功能";
                return Page();
            }
            existingFollow.ProfileMonthlyInvolver = true;
            existingFollow.UpdateTime = DateTime.Now;
        }

        await coinService.AddCreatorIncomeAsync(
            ProfileID,
            involveValue * Parameters.MonthlyInvolveShareRatio,
            spendInfo with { Type = CoinTransactionType.RevenueShare, CounterpartyProfileId = UserID, Note = "創作者每月贊助分潤" }, cancellationToken);

        Involving existingInvolving = await Context.Involvings
            .Where(i => i.ProfileID == ProfileID)
            .Where(i => i.InvolverID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingInvolving != null)
        {
            existingInvolving.Value = involveValue;
            existingInvolving.MonthlyValue += involveValue;
            existingInvolving.TotalValue += involveValue;
            existingInvolving.LastTime = DateTime.Now;
        }
        else
        {
            Involving newInvolving = new Involving()
            {
                Value = involveValue,
                MonthlyValue = involveValue,
                TotalValue = involveValue,
                LastTime = DateTime.Now,
                InvolverID = UserID,
                ProfileID = ProfileID
            };
            Context.Involvings.Add(newInvolving);
        }

        await Context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await ReloadAfterCoinsChangedAsync();

        StatusMessage = "每月Involve成功，感謝以實體行動鼓勵創作";

        var toasts = await AchievementService.EvaluateAsync(
            Involver.ProfileID,
            [.. AchievementTriggers.Sponsored, AchievementMetric.CreatorsFollowed, AchievementMetric.NovelsFollowed], cancellationToken);

        // 收到贊助的作者也有成就；通知不顯示給贊助者
        await AchievementService.EvaluateAsync(ProfileID, [AchievementMetric.SponsorshipsReceived, AchievementMetric.Followers], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        // 成功後轉址，重新整理頁面才不會再送出一次表單、再扣一次款
        return RedirectToPage(new { id = ProfileID });
    }

    [AllowBannedMember("只會減少影響")]
    public async Task<IActionResult> OnPostUnInvolveAsync(string id, CancellationToken cancellationToken = default)
    {
        ProfileID = id;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        Follow follow = await Context.Follows
            .Where(f => f.ProfileID == ProfileID)
            .Where(f => f.FollowerID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (follow == null)
        {
            StatusMessage = "Error: 無效操作";
            return Page();
        }
        else
        {
            if (!IsMonthlyInvolver(follow))
            {
                StatusMessage = "Error: 您沒有每月Involve這部創作";
                return Page();
            }
            follow.ProfileMonthlyInvolver = false;
            follow.NovelMonthlyInvolver = false;
        }
        await Context.SaveChangesAsync(cancellationToken);
        HasMonthlyInvolve = false;
        StatusMessage = "UnInvolve成功";
        return Page();
    }
}