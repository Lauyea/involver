using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels.Profiles;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class InteractionModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public DataAccess.Models.Profile Profile { get; set; }

    /// <summary>
    /// 第一頁的評論
    /// </summary>
    public List<InteractionRow> Comments { get; private set; }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        Comments = await GetCommentsAsync(id, 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        var comments = await GetCommentsAsync(id, pageIndex, cancellationToken);

        return Partial("_InteractionListPartial", comments);
    }

    /// <summary>
    /// 會員在看得到的作品裡發表的評論，依更新時間由新到舊。所在的作品只取標題，不讀作品的內文
    /// </summary>
    /// <param name="id">會員的 ProfileID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁評論</returns>
    private async Task<List<InteractionRow>> GetCommentsAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        return await Context.Comments
            .WhereReadable(User.ToContentViewer(UserManager.GetUserId(User)), DateTime.UtcNow)
            .Where(c => c.ProfileID == id)
            .Where(c => c.Content != "")
            .OrderByDescending(c => c.UpdateTime)
            .Skip((pageIndex - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .Select(c => new InteractionRow
            {
                Content = c.Content,
                Block = c.Block,
                UpdateTime = c.UpdateTime,
                NovelID = c.NovelID,
                EpisodeID = c.EpisodeID,
                ArticleID = c.ArticleID,
                WorkTitle = c.NovelID != null ? c.Novel.Title : c.EpisodeID != null ? c.Episode.Title : c.Article.Title,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }
}
