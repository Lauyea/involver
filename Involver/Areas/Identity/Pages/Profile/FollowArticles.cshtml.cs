using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Services;

using Involver.Common;
using Involver.Models.ViewModels.Lists;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class FollowArticlesModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public DataAccess.Models.Profile Profile { get; set; }

    /// <summary>
    /// 第一頁的文章
    /// </summary>
    public List<PostListRow> Articles { get; private set; }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        Articles = await GetArticlesAsync(id, 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        var articles = await GetArticlesAsync(id, pageIndex, cancellationToken);

        return Partial("_FollowArticleListPartial", articles);
    }

    /// <summary>
    /// 追蹤的創作者發表的文章，依更新時間由新到舊。只取列表要顯示的欄位，不讀內文
    /// </summary>
    /// <param name="id">追蹤者的 ProfileID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁文章</returns>
    private async Task<List<PostListRow>> GetArticlesAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var followedProfileIds = await Context.Follows
            .Where(f => f.FollowerID == id && f.ProfileID != null)
            .Select(f => f.ProfileID)
            .ToListAsync(cancellationToken);

        return await Context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => followedProfileIds.Contains(a.ProfileID) && a.Type == ArticleType.General)
            .OrderByDescending(a => a.UpdateTime)
            .Skip((pageIndex - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .Select(a => new PostListRow
            {
                ArticleID = a.ArticleID,
                Title = a.Title,
                AuthorName = a.Profile.UserName,
                UpdateTime = a.UpdateTime,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }
}