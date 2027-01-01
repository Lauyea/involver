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
public class MessagesModel(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 互動紀錄裡的一則留言
    /// </summary>
    public class MessageViewModel
    {
        /// <summary>
        /// 留言內容的純文字預覽
        /// </summary>
        public string Content { get; set; }

        /// <summary>
        /// 被留言的評論的純文字預覽
        /// </summary>
        public string CommentPreview { get; set; }

        /// <summary>
        /// 捲動到評論並打開留言的站內網址；作品已不存在時為 null
        /// </summary>
        public string Url { get; set; }

        /// <summary>
        /// 留言的更新時間
        /// </summary>
        public DateTime UpdateTime { get; set; }
    }

    public DataAccess.Models.Profile Profile { get; set; }

    /// <summary>
    /// 第一頁的留言
    /// </summary>
    public List<MessageViewModel> Messages { get; set; }

    /// <summary>
    /// 取得使用者的留言，並找出每則留言所在的頁面；只列目前的觀看者看得到的作品
    /// </summary>
    /// <param name="id">使用者 ID</param>
    /// <param name="pageIndex">頁碼（從 1 開始）</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task<List<MessageViewModel>> GetMessagesAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var messages = await Context.Messages
            .Include(m => m.Comment)
            .WhereReadable(User.ToContentViewer(UserManager.GetUserId(User)), DateTime.UtcNow)
            .Where(m => m.ProfileID == id)
            .OrderByDescending(m => m.UpdateTime)
            .Skip((Math.Max(pageIndex, 1) - 1) * Parameters.PageSize)
            .Take(Parameters.PageSize)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var targets = await CommentTargets.ResolveManyAsync(Context, messages.Select(m => m.Comment), cancellationToken);

        return messages
            .Select(m => new MessageViewModel
            {
                // 被封鎖的內容不在個人頁顯示：安價截止後不能刪除，違規內容只能靠封鎖處理（Issue #403）
                Content = BlockedContentHelper.Preview(m.Content, m.Block, Parameters.ContentLength),
                CommentPreview = m.Comment == null ? null : BlockedContentHelper.Preview(m.Comment.Content, m.Comment.Block, Parameters.SmallContentLength),
                Url = targets.TryGetValue(m.CommentID, out var target) ? target.RepliesUrl(m.CommentID, m.MessageID) : null,
                UpdateTime = m.UpdateTime,
            })
            .ToList();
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

        Messages = await GetMessagesAsync(id, 1, cancellationToken);

        return Page();
    }

    public async Task<IActionResult> OnGetLoadMoreAsync(string id, int pageIndex, CancellationToken cancellationToken)
    {
        var messages = await GetMessagesAsync(id, pageIndex, cancellationToken);
        return Partial("_MessageListPartial", messages);
    }
}
