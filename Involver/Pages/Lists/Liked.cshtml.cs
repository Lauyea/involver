using DataAccess.Data;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Lists;

/// <summary>
/// 喜歡的內容（Issue #286）：自己喜歡過的文章與小說，最近喜歡的在前。只有自己看得到
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Authorize]
public class LikedModel(IContentListService contentListService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 喜歡的作品
    /// </summary>
    public LikedWorksPage Liked { get; private set; }

    /// <summary>
    /// 載入喜歡的作品
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Liked = await contentListService.GetLikedAsync(userManager.GetUserId(User), cancellationToken);
    }
}
