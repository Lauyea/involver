using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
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

public class EditModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
    VotingEndService votingEndService,
    ICharacterRecruitmentService recruitmentService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Episode Episode { get; set; }

    /// <summary>
    /// 發布方式（Issue #270）：只有排定中、尚未發布的章節可以修改發布時間或改為立即發布
    /// </summary>
    [BindProperty]
    public EpisodePublishForm PublishForm { get; set; } = new();

    /// <summary>
    /// 章節是否排定中、尚未發布
    /// </summary>
    public bool IsSchedulePending { get; set; }

    /// <summary>
    /// 這一篇依哪次投票的結果寫成（Issue #301 拆出的作者標記），可以修改或清除
    /// </summary>
    [BindProperty]
    public EpisodeBasedOnVotingForm BasedOnVoting { get; set; } = new();

    /// <summary>
    /// 這一章出場的讀者原創角色
    /// </summary>
    [BindProperty]
    public EpisodeCharactersForm Characters { get; set; } = new();

    /// <summary>
    /// 編輯章節；排定中的章節可以修改發布時間或改為立即發布（Issue #270）
    /// </summary>
    /// <param name="id">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>編輯頁</returns>
    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Episode = await Context.Episodes
            .Include(e => e.Novel).FirstOrDefaultAsync(m => m.EpisodeID == id && !m.IsDeleted && !m.Novel.IsDeleted, cancellationToken);

        if (Episode == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, Episode.Novel,
                                              NovelOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        BasedOnVoting.Options = await EpisodeBasedOnVotingForm.LoadOptionsAsync(
            Context, votingEndService, Episode.NovelID, Episode.EpisodeID, Episode.BasedOnVotingID, cancellationToken);
        BasedOnVoting.VotingId = Episode.BasedOnVotingID;
        Characters = EpisodeCharactersForm.Create(
            await recruitmentService.GetEpisodeCharacterOptionsAsync(Episode.NovelID, Episode.EpisodeID, cancellationToken));

        IsSchedulePending = !Episode.IsPublished(DateTime.UtcNow);
        if (IsSchedulePending)
        {
            PublishForm = new EpisodePublishForm
            {
                Schedule = true,
                ScheduledAt = EpisodePublishing.UtcToTaiwan(Episode.PublishAt!.Value),
            };
        }

        return Page();
    }

    /// <summary>
    /// 儲存章節的標題、內容，以及排定中章節的發布方式
    /// </summary>
    /// <param name="id">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時回到小說頁</returns>
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;

        // Fetch data from DB to get OwnerID.
        Episode episode = await Context
            .Episodes
            .Include(e => e.Novel)
            .FirstOrDefaultAsync(a => a.EpisodeID == id && !a.IsDeleted && !a.Novel.IsDeleted, cancellationToken);

        if (episode == null)
        {
            return NotFound();
        }

        // 先確認權限再載入選項：採用但還沒出場的角色只有作者與投稿人看得到，表單有誤回到頁面時也不能讓其他人看到
        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, episode.Novel,
                                              NovelOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        IsSchedulePending = !episode.IsPublished(nowUtc);

        // 表單有誤回到頁面時也要有選項；沒有可選的投票時欄位不顯示，維持原本的標記
        BasedOnVoting.Options = await EpisodeBasedOnVotingForm.LoadOptionsAsync(
            Context, votingEndService, episode.NovelID, id, episode.BasedOnVotingID, cancellationToken);
        if (BasedOnVoting.Options.Count == 0)
        {
            BasedOnVoting.VotingId = episode.BasedOnVotingID;
        }

        Characters.Options = await recruitmentService.GetEpisodeCharacterOptionsAsync(episode.NovelID, id, cancellationToken);

        if (Episode.Content?.Length > Parameters.ArticleLength)
        {
            return Page();
        }

        ModelState.AddErrorIfTooComplex("Episode.Content", Episode.Content);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (!EpisodeVotingLink.IsAllowed(BasedOnVoting.Options, BasedOnVoting.VotingId, episode.BasedOnVotingID))
        {
            // 下拉選單回到原本的標記；不然會顯示「不是依投票寫成」，作者再存一次就清掉了。
            // 先移除送來的值（tag helper 會優先顯示它），再加上錯誤訊息
            ModelState.Remove($"{nameof(BasedOnVoting)}.{nameof(EpisodeBasedOnVotingForm.VotingId)}");
            ModelState.AddModelError($"{nameof(BasedOnVoting)}.{nameof(EpisodeBasedOnVotingForm.VotingId)}", CreateModel.BasedOnVotingError);
            BasedOnVoting.VotingId = episode.BasedOnVotingID;
            return Page();
        }

        episode.BasedOnVotingID = BasedOnVoting.VotingId;

        // 已發布的章節不能改回未發布，發布方式只對排定中的章節有效
        if (!episode.IsPublished(nowUtc))
        {
            if (!PublishForm.TryGetPublishAt(nowUtc, out var publishAt, out var publishError))
            {
                ModelState.AddModelError($"{nameof(PublishForm)}.{nameof(EpisodePublishForm.ScheduledAt)}", publishError);
                return Page();
            }

            // 改為立即發布時記下發布當下的時間（Issue #294）
            episode.PublishAt = publishAt ?? nowUtc;
            episode.IsScheduled = publishAt != null;
            if (publishAt is { } scheduledAt)
            {
                // 修改發布時間：更新時間跟著改成新的發布時間
                episode.UpdateTime = EpisodePublishing.UtcToServerLocal(scheduledAt);
            }
            else
            {
                // 取消排定、改為立即發布
                episode.UpdateTime = DateTime.Now;
                episode.Novel.UpdateTime = DateTime.Now;
            }
        }
        // 剛發布（LookBack 內）的章節不改更新時間：排程用它推進小說的更新時間，改成編輯時間會讓小說被排到最近更新。
        // Issue #294 起立即發布的章節也有發布時間，同樣適用
        else if (episode.PublishAt == null || episode.PublishAt <= nowUtc - ScheduledEpisodePublisher.LookBack)
        {
            episode.UpdateTime = DateTime.Now;
        }

        // 擁有者是小說的作者，不是編輯的人：管理員編輯別人的章節時不能變成管理員的。
        // 舊資料沒有擁有者時補上小說的作者
        episode.OwnerID ??= episode.Novel.ProfileID;
        episode.Content = Episode.Content;
        episode.Title = Episode.Title;


        try
        {
            await Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!EpisodeExists(Episode.EpisodeID))
            {
                return NotFound();
            }
            else
            {
                throw;
            }
        }

        await recruitmentService.UpdateEpisodeCharactersAsync(episode.EpisodeID, Characters.OriginalIds, Characters.SelectedIds, cancellationToken);

        return RedirectToPage("/Novels/Details", "OnGet", new { id = episode.NovelID }, "EpisodeHead");
    }

    private bool EpisodeExists(int id)
    {
        return Context.Episodes.Any(e => e.EpisodeID == id);
    }
}