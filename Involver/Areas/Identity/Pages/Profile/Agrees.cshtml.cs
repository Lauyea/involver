using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Identity.Pages.Profile;

[AllowAnonymous]
public class AgreesModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 互動紀錄裡的一個讚
    /// </summary>
    public class AgreeViewModel
    {
        /// <summary>
        /// 被讚的評論或留言的純文字預覽
        /// </summary>
        public string Content { get; set; }

        /// <summary>
        /// 被讚的內容所在位置的站內網址；作品已不存在時為 null
        /// </summary>
        public string Url { get; set; }

        /// <summary>
        /// 連結文字：評論顯示作品標題，留言顯示所屬評論的預覽
        /// </summary>
        public string DestinationTitle { get; set; }

        /// <summary>
        /// 按讚的時間
        /// </summary>
        public DateTime UpdateTime { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }
    public List<AgreeViewModel> Agrees { get; set; }

    /// <summary>
    /// 取得使用者按過的讚，並找出被讚的評論或留言所在的頁面；只列目前的觀看者看得到的作品
    /// </summary>
    /// <param name="id">使用者 ID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task<List<AgreeViewModel>> GetAgreesAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var agrees = await Context.Agrees
            .Include(a => a.Comment)
            .Include(a => a.Message).ThenInclude(m => m.Comment)
            .WhereReadable(User.ToContentViewer(UserManager.GetUserId(User)), DateTime.UtcNow)
            .Where(a => a.ProfileID == id)
            .OrderByDescending(a => a.UpdateTime)
            .Skip((Math.Max(pageIndex, 1) - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var comments = agrees.Select(a => a.Comment ?? a.Message?.Comment);
        var targets = await CommentTargets.ResolveManyAsync(Context, comments, cancellationToken);

        var agreeViewModels = new List<AgreeViewModel>();

        foreach (var agree in agrees)
        {
            var vm = new AgreeViewModel
            {
                UpdateTime = agree.UpdateTime
            };

            if (agree.Comment != null)
            {
                vm.Content = BlockedContentHelper.Preview(agree.Comment.Content, agree.Comment.Block, Parameters.ContentLength);

                if (targets.TryGetValue(agree.Comment.CommentID, out var target))
                {
                    vm.Url = target.CommentUrl(agree.Comment.CommentID);
                    vm.DestinationTitle = target.Title;
                }
                else
                {
                    vm.DestinationTitle = "（作品已不存在）";
                }
            }
            else if (agree.Message != null)
            {
                vm.Content = BlockedContentHelper.Preview(agree.Message.Content, agree.Message.Block, Parameters.ContentLength);
                vm.DestinationTitle = agree.Message.Comment is { } comment
                    ? BlockedContentHelper.Preview(comment.Content, comment.Block, Parameters.SmallContentLength)
                    : "（評論已不存在）";

                if (targets.TryGetValue(agree.Message.CommentID, out var target))
                {
                    vm.Url = target.RepliesUrl(agree.Message.CommentID, agree.Message.MessageID);
                }
            }

            agreeViewModels.Add(vm);
        }

        return agreeViewModels;
    }

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
    {
        Profile = await Context.Profiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProfileID == id, cancellationToken);

        if (Profile == null)
        {
            return NotFound();
        }

        Agrees = await GetAgreesAsync(id, 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var agrees = await GetAgreesAsync(id, pageIndex, cancellationToken);
        return Partial("_AgreeListPartial", agrees);
    }
}
