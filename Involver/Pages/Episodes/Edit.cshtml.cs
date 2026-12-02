using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Authorization.Novel;
using Involver.Common;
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
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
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
            .Include(e => e.Novel).FirstOrDefaultAsync(m => m.EpisodeID == id, cancellationToken);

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
        var publishAtBefore = await Context.Episodes
            .Where(e => e.EpisodeID == id)
            .Select(e => e.PublishAt)
            .FirstOrDefaultAsync(cancellationToken);
        IsSchedulePending = publishAtBefore > nowUtc;

        if (Episode.Content?.Length > Parameters.ArticleLength)
        {
            return Page();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Fetch data from DB to get OwnerID.
        Episode episode = await Context
            .Episodes
            .Include(e => e.Novel)
            .FirstOrDefaultAsync(a => a.EpisodeID == id, cancellationToken);

        if (episode == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, episode.Novel,
                                              NovelOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 已發布的章節不能改回未發布，發布方式只對排定中的章節有效
        if (!episode.IsPublished(nowUtc))
        {
            if (!PublishForm.TryGetPublishAt(nowUtc, out var publishAt, out var publishError))
            {
                ModelState.AddModelError($"{nameof(PublishForm)}.{nameof(EpisodePublishForm.ScheduledAt)}", publishError);
                return Page();
            }

            episode.PublishAt = publishAt;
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
        // 剛依排程發布（LookBack 內）的章節不改更新時間：排程用它推進小說的更新時間，改成編輯時間會讓小說被排到最近更新
        else if (episode.PublishAt == null || episode.PublishAt <= nowUtc - ScheduledEpisodePublisher.LookBack)
        {
            episode.UpdateTime = DateTime.Now;
        }

        episode.OwnerID = UserManager.GetUserId(User);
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

        // 成就屬於執行操作的人：管理員編輯/刪除別人的內容時，不可替作者跳成就，否則 Toast 會顯示在管理員畫面上
        var actorId = UserManager.GetUserId(User);

        var toasts = await AchievementService.FirstTimeEditAsync(actorId);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        return RedirectToPage("/Novels/Details", "OnGet", new { id = episode.NovelID }, "EpisodeHead");
    }

    private bool EpisodeExists(int id)
    {
        return Context.Episodes.Any(e => e.EpisodeID == id);
    }
}