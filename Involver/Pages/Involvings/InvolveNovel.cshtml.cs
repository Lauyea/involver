using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services;

using Involver.Common;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Involvings;

[AllowAnonymous]
public class InvolveNovelModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICoinService coinService,
IConfiguration configuration) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Involving Involving { get; set; }

    /// <summary>
    /// 要 Involve 的小說；已刪除或被封鎖時為 null，頁面只能取消每月 Involve
    /// </summary>
    public Novel Novel { get; set; }
    public int NovelID { get; set; }
    public string UserID { get; set; }

    public Profile Involver { get; set; }

    /// <summary>
    /// 登入者就是這部創作的作者。Involve 是讀者對創作者的支持，不能 Involve 自己
    /// </summary>
    public bool IsSelf => UserID != null && UserID == Novel?.ProfileID;

    /// <summary>
    /// 不能 Involve 的原因；可以時為 null
    /// </summary>
    public InvolveRefusal? Refusal => InvolveRefusals.Find(IsSelf, Novel?.Profile);

    /// <summary>
    /// 是否開放新的每月 Involve，見 <see cref="MonthlyInvolve"/>
    /// </summary>
    public bool IsMonthlyEnabled => MonthlyInvolve.IsEnabled(configuration);

    /// <summary>
    /// 登入者已經設定每月 Involve
    /// </summary>
    public bool HasMonthlyInvolve { get; private set; }

    /// <summary>
    /// 載入小說與登入者；已刪除、被封鎖，或登入者不是成員的私人房間不能 Involve，當作不存在
    /// </summary>
    /// <param name="id">NovelID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task LoadAsync(int id, CancellationToken cancellationToken)
    {
        UserID = UserManager.GetUserId(User);
        Novel = await Context.Novels
            .Include(n => n.Profile)
            .WhereInteractable(UserID)
            .Where(n => n.NovelID == id)
            .FirstOrDefaultAsync(cancellationToken);
        Involver = await Context.Profiles
            .Where(p => p.ProfileID == UserID)
            .FirstOrDefaultAsync(cancellationToken);
        HasMonthlyInvolve = await Context.Follows
            .AnyAsync(f => f.NovelID == id && f.FollowerID == UserID && f.NovelMonthlyInvolver, cancellationToken);
    }

    /// <summary>
    /// In 幣是直接以 SQL 更新，追蹤中的實體仍是舊值，重新載入後頁面與成就計算才會拿到最新的餘額
    /// </summary>
    private async Task ReloadAfterCoinsChangedAsync()
    {
        await Context.Entry(Involver).ReloadAsync();
        await Context.Entry(Novel).ReloadAsync();
    }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken = default)
    {
        NovelID = id;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        if (Novel != null)
        {
            return Page();
        }

        // 小說不公開時，還有每月 Involve 的讀者仍然要能取消；頁面只顯示取消，不寫出作品資訊
        return HasMonthlyInvolve ? Page() : NotFound();
    }

    /// <summary>
    /// 單次贊助作品
    /// </summary>
    /// <param name="id">NovelID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostSingleInvolveAsync(int id, CancellationToken cancellationToken)
    {
        NovelID = id;
        await LoadAsync(NovelID, cancellationToken);

        if (UserID == null)
        {
            return Challenge();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (Novel == null)
        {
            return NotFound();
        }

        // 頁面會說明原因，不顯示 Involve 的表單
        if (Refusal != null)
        {
            return Page();
        }

        await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);

        var spendInfo = new CoinTransactionInfo(
            CoinTransactionType.InvolveNovel,
            CoinReferenceType.Novel,
            NovelID.ToString(),
            CounterpartyProfileId: Novel.ProfileID);
        if (!await coinService.TrySpendAsync(UserID, Involving.Value, spendInfo, cancellationToken: cancellationToken))
        {
            ModelState.AddModelError(Involving.Value.ToString(), "帳戶餘額不足");
            return Page();
        }
        await coinService.AddCreatorIncomeAsync(
            Novel.ProfileID,
            Involving.Value * Parameters.DirectInvolveShareRatio,
            spendInfo with { Type = CoinTransactionType.RevenueShare, CounterpartyProfileId = UserID, Note = "創作直接贊助分潤" }, cancellationToken);
        await coinService.AddNovelCoinsAsync(NovelID, Involving.Value, cancellationToken);

        Involving existingInvolving = await Context.Involvings
            .Where(i => i.NovelID == NovelID)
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
                NovelID = NovelID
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
        await AchievementService.EvaluateAsync(Novel.ProfileID, [.. AchievementTriggers.NovelSponsorshipReceived, AchievementMetric.Followers], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        // 成功後轉址，重新整理頁面才不會再送出一次表單、再扣一次款
        return RedirectToPage(new { id = NovelID });
    }

    /// <summary>
    /// 每月贊助作品
    /// </summary>
    /// <param name="id">NovelID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostMonthlyInvolveAsync(int id, CancellationToken cancellationToken)
    {
        NovelID = id;
        int involveValue = 150;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        if (Novel == null)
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
        var spendInfo = new CoinTransactionInfo(
            CoinTransactionType.MonthlyInvolveNovel,
            CoinReferenceType.Novel,
            NovelID.ToString(),
            CounterpartyProfileId: Novel.ProfileID);
        if (!await coinService.TrySpendAsync(UserID, involveValue, spendInfo, cancellationToken: cancellationToken))
        {
            StatusMessage = "Error: 帳戶餘額不足";
            return Page();
        }

        Follow existingFollow = await Context.Follows
            .Where(f => f.NovelID == NovelID)
            .Where(f => f.FollowerID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingFollow == null)
        {
            Follow newFollow = new Follow
            {
                FollowerID = UserID,
                NovelMonthlyInvolver = true,
                UpdateTime = DateTime.Now,
                NovelID = NovelID
            };
            Context.Follows.Add(newFollow);
        }
        else
        {
            if (existingFollow.NovelMonthlyInvolver)
            {
                // 交易沒有提交，剛才的扣款會一併還原
                StatusMessage = "已經Involve過了，如要繼續Involve，可以使用直接Involve的功能";
                return Page();
            }
            existingFollow.NovelMonthlyInvolver = true;
            existingFollow.UpdateTime = DateTime.Now;
        }

        await coinService.AddCreatorIncomeAsync(
            Novel.ProfileID,
            involveValue * Parameters.MonthlyInvolveShareRatio,
            spendInfo with { Type = CoinTransactionType.RevenueShare, CounterpartyProfileId = UserID, Note = "創作每月贊助分潤" }, cancellationToken);
        await coinService.AddNovelCoinsAsync(NovelID, involveValue, cancellationToken);

        Involving existingInvolving = await Context.Involvings
            .Where(i => i.NovelID == NovelID)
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
                NovelID = NovelID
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
        await AchievementService.EvaluateAsync(Novel.ProfileID, [.. AchievementTriggers.NovelSponsorshipReceived, AchievementMetric.Followers], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        // 成功後轉址，重新整理頁面才不會再送出一次表單、再扣一次款
        return RedirectToPage(new { id = NovelID });
    }

    /// <summary>
    /// 取消每月贊助。小說已刪除或被封鎖時也能取消
    /// </summary>
    /// <param name="id">NovelID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [AllowBannedMember("只會減少影響")]
    public async Task<IActionResult> OnPostUnInvolveAsync(int id, CancellationToken cancellationToken = default)
    {
        NovelID = id;
        await LoadAsync(id, cancellationToken);
        if (UserID == null)
        {
            return Challenge();
        }

        Follow follow = await Context.Follows
            .Where(f => f.NovelID == NovelID)
            .Where(f => f.FollowerID == UserID)
            .FirstOrDefaultAsync(cancellationToken);

        if (follow == null)
        {
            StatusMessage = "Error: 無效操作";
        }
        else if (!follow.NovelMonthlyInvolver)
        {
            StatusMessage = "Error: 您沒有每月Involve這部創作";
        }
        else
        {
            follow.NovelMonthlyInvolver = false;
            await Context.SaveChangesAsync(cancellationToken);
            HasMonthlyInvolve = false;
            StatusMessage = "UnInvolve成功";
        }

        // 小說不公開時沒有頁面可以顯示，回到自己的 Involve 紀錄
        return Novel != null
            ? Page()
            : RedirectToPage("/Profile/Involving", new { area = "Identity", id = UserID });
    }
}