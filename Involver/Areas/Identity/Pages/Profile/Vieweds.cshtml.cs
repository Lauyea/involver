using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class ViewesModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public class ViewedNovelViewModel
    {
        public int NovelID { get; set; }
        public string Title { get; set; }
        public string Introduction { get; set; }
        public DateTime ViewDate { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public List<ViewedNovelViewModel> Novels { get; set; }

    /// <summary>
    /// 取得一頁看過的小說
    /// </summary>
    /// <param name="id">會員 ID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁紀錄</returns>
    private async Task<List<ViewedNovelViewModel>> GetViewedNovelsAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        if (id != userId)
        {
            return new List<ViewedNovelViewModel>(); // Or handle as an error
        }

        // 在資料庫端排序、分頁，只取列表需要的欄位
        var rows = await Context.Set<NovelViewer>()
            .Where(nv => nv.ProfileID == id)
            .WhereNovelReadable(nv => nv.Novel, User.ToContentViewer(userId))
            .OrderByDescending(nv => nv.ViewDate)
            .Skip((pageIndex - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .Select(nv => new
            {
                nv.NovelID,
                nv.Novel.Title,
                nv.Novel.Introduction,
                nv.ViewDate,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var novels = rows
            .Select(r => new ViewedNovelViewModel
            {
                NovelID = r.NovelID,
                Title = r.Title,
                Introduction = r.Introduction.ToPlainTextPreview(Parameters.ContentLength),
                ViewDate = r.ViewDate,
            })
            .ToList();

        return novels;
    }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken = default)
    {
        Profile = await Context.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        var userId = UserManager.GetUserId(User);
        if (id != userId)
        {
            return Forbid();
        }

        Novels = await GetViewedNovelsAsync(id, pageIndex: 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken = default)
    {
        // 觀看紀錄只有本人看得到，載入下一頁也要檢查
        if (id != UserManager.GetUserId(User))
        {
            return Forbid();
        }

        var novels = await GetViewedNovelsAsync(id, pageIndex, cancellationToken);
        return Partial("_ViewedNovelListPartial", novels);
    }
}
