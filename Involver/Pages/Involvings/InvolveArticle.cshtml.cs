using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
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
public class InvolveArticleModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ICoinService coinService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Involving Involving { get; set; }
    public Article Article { get; set; }
    public Profile Involver { get; set; }
    public int ArticleID { get; set; }
    public string UserID { get; set; }

    /// <summary>
    /// 登入者就是這篇文章的作者。Involve 是讀者對創作者的支持，不能 Involve 自己
    /// </summary>
    public bool IsSelf => UserID != null && UserID == Article?.ProfileID;

    /// <summary>
    /// 不能 Involve 的原因；可以時為 null
    /// </summary>
    public InvolveRefusal? Refusal => InvolveRefusals.Find(IsSelf, Article?.Profile);

    /// <summary>
    /// 載入文章與登入者；已刪除、被封鎖的文章，以及公告與意見回饋不能 Involve，當作不存在
    /// </summary>
    /// <param name="id">ArticleID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task LoadAsync(int id, CancellationToken cancellationToken)
    {
        UserID = UserManager.GetUserId(User);
        if (UserID != null)
        {
            Involver = await Context.Profiles.FindAsync([UserID], cancellationToken);
        }
        Article = await Context.Articles
            .Include(a => a.Profile)
            .WhereInteractable()
            .Where(a => a.ArticleID == id && a.Type == ArticleType.General)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken = default)
    {
        ArticleID = id;
        await LoadAsync(id, cancellationToken);

        if (UserID == null)
        {
            return Challenge();
        }

        if (Article != null)
        {
            return Page();
        }
        else
        {
            return NotFound();
        }
    }

    /// <summary>
    /// 贊助文章
    /// </summary>
    /// <param name="id">ArticleID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        ArticleID = id;
        await LoadAsync(ArticleID, cancellationToken);

        if (UserID == null)
        {
            return Challenge();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (Article == null)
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
            CoinTransactionType.InvolveArticle,
            CoinReferenceType.Article,
            ArticleID.ToString(),
            CounterpartyProfileId: Article.ProfileID);
        if (!await coinService.TrySpendAsync(UserID, Involving.Value, spendInfo, cancellationToken: cancellationToken))
        {
            ModelState.AddModelError(Involving.Value.ToString(), "帳戶餘額不足");
            return Page();
        }
        await coinService.AddCreatorIncomeAsync(
            Article.ProfileID,
            Involving.Value * Parameters.DirectInvolveShareRatio,
            spendInfo with { Type = CoinTransactionType.RevenueShare, CounterpartyProfileId = UserID, Note = "文章直接贊助分潤" }, cancellationToken);
        await coinService.AddArticleCoinsAsync(ArticleID, Involving.Value, cancellationToken);

        Involving existingInvolving = await Context.Involvings
            .Where(i => i.ArticleID == ArticleID)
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
                ArticleID = ArticleID
            };
            Context.Involvings.Add(newInvolving);
        }
        await Context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // In 幣是直接以 SQL 更新，重新載入才會拿到最新的已使用 In 幣供成就計算
        await Context.Entry(Involver).ReloadAsync(cancellationToken);

        var toasts = await AchievementService.EvaluateAsync(
            Involver.ProfileID,
            [.. AchievementTriggers.Sponsored, AchievementMetric.CreatorsFollowed, AchievementMetric.NovelsFollowed], cancellationToken);

        // 收到贊助的作者也有成就；通知不顯示給贊助者
        await AchievementService.EvaluateAsync(Article.ProfileID, [AchievementMetric.SponsorshipsReceived, AchievementMetric.Followers], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        return RedirectToPage("/Articles/Details", "OnGet", new { id = Article.ArticleID });
    }
}