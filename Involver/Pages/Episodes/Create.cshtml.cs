using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Authorization.Novel;
using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Episodes;

public class CreateModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService,
    VotingEndService votingEndService,
    ICharacterRecruitmentService recruitmentService,
    ILogger<CreateModel> logger) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 新增章節的表單；「依哪次投票寫成」預設選同作品上一集已結束的投票
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新增章節頁</returns>
    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        Novel = await Context.Novels.Where(n => n.NovelID == id && !n.IsDeleted).SingleOrDefaultAsync(cancellationToken);
        if (Novel == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                                    User, Novel,
                                                    NovelOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        BasedOnVoting.Options = await EpisodeBasedOnVotingForm.LoadOptionsAsync(Context, votingEndService, Novel.NovelID, null, null, cancellationToken);
        BasedOnVoting.VotingId = await EpisodeVotingLink.GetDefaultVotingIdAsync(Context, Novel.NovelID, BasedOnVoting.Options, DateTime.UtcNow, cancellationToken);
        Characters = EpisodeCharactersForm.Create(await recruitmentService.GetEpisodeCharacterOptionsAsync(Novel.NovelID, null, cancellationToken));

        return Page();
    }

    [BindProperty]
    public Episode Episode { get; set; }

    /// <summary>
    /// 發布方式：立即發布或排定時間（Issue #270）
    /// </summary>
    [BindProperty]
    public EpisodePublishForm PublishForm { get; set; } = new();

    /// <summary>
    /// 這一篇依哪次投票的結果寫成（Issue #301 拆出的作者標記）
    /// </summary>
    [BindProperty]
    public EpisodeBasedOnVotingForm BasedOnVoting { get; set; } = new();

    /// <summary>
    /// 這一章出場的讀者原創角色
    /// </summary>
    [BindProperty]
    public EpisodeCharactersForm Characters { get; set; } = new();

    public string ErrorMessage { get; set; }
    public Novel Novel { get; set; }

    /// <summary>
    /// 新增章節；可以立即發布或排定時間發布（Issue #270）
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時回到小說頁</returns>
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        Novel = await Context.Novels.Where(n => n.NovelID == id && !n.IsDeleted).FirstOrDefaultAsync(cancellationToken);
        if (Novel == null)
        {
            return NotFound();
        }

        // 先確認權限再載入選項：採用但還沒出場的角色只有作者與投稿人看得到，表單有誤回到頁面時也不能讓其他人看到
        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                                    User, Novel,
                                                    NovelOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 表單有誤回到頁面時也要有選項；沒有可選的投票時欄位不顯示，送來的值一律不採用
        BasedOnVoting.Options = await EpisodeBasedOnVotingForm.LoadOptionsAsync(Context, votingEndService, Novel.NovelID, null, null, cancellationToken);
        if (BasedOnVoting.Options.Count == 0)
        {
            BasedOnVoting.VotingId = null;
        }

        Characters.Options = await recruitmentService.GetEpisodeCharacterOptionsAsync(Novel.NovelID, null, cancellationToken);

        if (Episode.Content?.Length > Parameters.ArticleLength)
        {
            return Page();
        }

        ModelState.AddErrorIfTooComplex("Episode.Content", Episode.Content);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var nowUtc = DateTime.UtcNow;
        if (!PublishForm.TryGetPublishAt(nowUtc, out var publishAt, out var publishError))
        {
            ModelState.AddModelError($"{nameof(PublishForm)}.{nameof(EpisodePublishForm.ScheduledAt)}", publishError);
            return Page();
        }

        if (!EpisodeVotingLink.IsAllowed(BasedOnVoting.Options, BasedOnVoting.VotingId))
        {
            // 送來的值不在選項裡，下拉選單會顯示「不是依投票寫成」；明確清空，畫面與送出的值才一致
            ModelState.Remove($"{nameof(BasedOnVoting)}.{nameof(EpisodeBasedOnVotingForm.VotingId)}");
            ModelState.AddModelError($"{nameof(BasedOnVoting)}.{nameof(EpisodeBasedOnVotingForm.VotingId)}", BasedOnVotingError);
            BasedOnVoting.VotingId = null;
            return Page();
        }

        Episode.OwnerID = UserManager.GetUserId(User);

        Episode emptyEpisode = new()
        {
            Title = "temp title",
            Content = "temp content"
        };

        //Protect from overposting attacks
        if (await TryUpdateModelAsync<Episode>(
            emptyEpisode,
            "Episode",   // Prefix for form value.
            e => e.Title, e => e.Content))
        {
            // 排定發布的章節，更新時間就是發布時間；小說的更新時間等發布後由排程推進（InvolverEpisodePublishWork）。
            // 立即發布也記下發布時間（Issue #294），飛輪指標才能比較「投票結束」與「下一集發布」的先後
            emptyEpisode.PublishAt = publishAt ?? nowUtc;
            emptyEpisode.IsScheduled = publishAt != null;
            emptyEpisode.UpdateTime = publishAt is { } scheduledAt ? EpisodePublishing.UtcToServerLocal(scheduledAt) : DateTime.Now;
            emptyEpisode.NovelID = id;
            emptyEpisode.BasedOnVotingID = BasedOnVoting.VotingId;
            var tempUser = await Context.Profiles.FirstOrDefaultAsync(u => u.ProfileID == emptyEpisode.OwnerID, cancellationToken);
            emptyEpisode.OwnerID = Episode.OwnerID;
            emptyEpisode.IsLast = true;
            emptyEpisode.Views = 0;
            emptyEpisode.HasVoting = true;

            // 「其他章節改為非最後一集」與「新增章節」放在同一個交易，新增失敗時不會讓所有章節都不是最後一集。
            // 也移到授權檢查之後，未授權的請求不會改到章節。
            await using (var transaction = await Context.Database.BeginTransactionAsync(cancellationToken))
            {
                await SetOtherEpisodesNotLastAsync(id);

                Context.Episodes.Add(emptyEpisode);
                if (publishAt == null)
                {
                    Novel.UpdateTime = DateTime.Now;
                }
                await Context.SaveChangesAsync(cancellationToken);
                await recruitmentService.UpdateEpisodeCharactersAsync(emptyEpisode.EpisodeID, [], Characters.SelectedIds, cancellationToken);

                await transaction.CommitAsync(cancellationToken);
            }

            // 章節已經存檔，成就失敗只記錄；回報失敗會讓作者重送，多出一章
            List<Toast> toasts = [];
            await Context.TryFollowUpAsync(logger, "Episode achievements", emptyEpisode.EpisodeID,
                async token => toasts = await AchievementService.EvaluateAsync(Novel.ProfileID, AchievementTriggers.EpisodePublished, token), CancellationToken.None);

            if (toasts.Count > 0)
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }

            return RedirectToPage("/Novels/Details", "OnGet", new { id }, "EpisodeHead");
        }
        return Page();
    }

    /// <summary>
    /// 選了不能選的投票時的錯誤訊息（表單被竄改，或投票在填寫期間有變動）
    /// </summary>
    internal const string BasedOnVotingError = "請選擇這部作品之前的章節上、已經結束的投票。";

    /// <summary>
    /// 將小說既有的章節都設為非最後一集（直接在資料庫更新，不載入章節全文）
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    private async Task SetOtherEpisodesNotLastAsync(int novelId)
    {
        await Context.Episodes
            .Where(e => e.NovelID == novelId && e.IsLast)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.IsLast, false));
    }
}