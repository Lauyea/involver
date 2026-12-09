using System.Security.Claims;

using DataAccess.Data;
using DataAccess.Services;

using Involver.Authorization.Novel;
using Involver.Common;
using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.EpisodeList
{
    public class EpisodeListViewComponent : ViewComponent
    {
        private readonly ApplicationDbContext _context;

        private readonly IAuthorizationService _authorizationService;

        public EpisodeListViewComponent(ApplicationDbContext context, IAuthorizationService authorizationService)
        {
            _context = context;
            _authorizationService = authorizationService;
        }

        /// <summary>
        /// 取得小說某一頁的章節列表（只查列表需要的欄位，不載入章節全文）。
        /// 排定中、尚未發布的章節只列給作者與可以編輯小說的管理者（Issue #270）
        /// </summary>
        /// <param name="novelId">小說 ID</param>
        /// <param name="pageIndex">頁碼</param>
        /// <param name="pageSize">每頁筆數</param>
        /// <param name="cancellationToken">取消權杖（呼叫端沒有傳時用這次請求的）</param>
        /// <returns>章節列表 View</returns>
        public async Task<IViewComponentResult> InvokeAsync(int novelId, int pageIndex, int pageSize, CancellationToken cancellationToken = default)
        {
            var token = cancellationToken.CanBeCanceled ? cancellationToken : HttpContext.RequestAborted;
            var nowUtc = DateTime.UtcNow;
            var includeScheduled = await CanSeeScheduledAsync(novelId, token);

            var episodes = _context.Episodes
                .WhereVisible(nowUtc, includeScheduled)
                .Where(e => e.NovelID == novelId && e.IsDeleted == false)
                .OrderByDescending(e => e.EpisodeID)
                .Select(e => new EpisodeListItemViewModel
                {
                    EpisodeID = e.EpisodeID,
                    Title = e.Title,
                    UpdateTime = e.UpdateTime,
                    Views = e.Views,
                    ScheduledAtUtc = e.PublishAt > nowUtc ? e.PublishAt : null,
                })
                .AsNoTracking();

            var paginatedEpisodes = await PaginatedList<EpisodeListItemViewModel>.CreateAsync(episodes, pageIndex, pageSize, token);

            await MarkReadAsync(paginatedEpisodes, token);

            return View(paginatedEpisodes);
        }

        /// <summary>
        /// 標記目前使用者讀過、讀完的章節（只查這一頁的章節）
        /// </summary>
        /// <param name="episodes">這一頁的章節</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task MarkReadAsync(List<EpisodeListItemViewModel> episodes, CancellationToken cancellationToken)
        {
            var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId == null || episodes.Count == 0)
            {
                return;
            }

            var episodeIds = episodes.Select(e => e.EpisodeID).ToList();
            var reads = await _context.EpisodeReads
                .Where(r => r.ProfileId == userId && episodeIds.Contains(r.EpisodeId))
                .Select(r => new { r.EpisodeId, r.ReachedEnd })
                .AsNoTracking()
                .ToDictionaryAsync(r => r.EpisodeId, r => r.ReachedEnd, cancellationToken);

            foreach (var episode in episodes)
            {
                if (reads.TryGetValue(episode.EpisodeID, out var reachedEnd))
                {
                    episode.Read = true;
                    episode.ReachedEnd = reachedEnd;
                }
            }
        }

        /// <summary>
        /// 目前的使用者是否看得到這部小說排定中的章節（作者本人或可以編輯小說的管理者）
        /// </summary>
        /// <param name="novelId">小說 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>看得到時為 true</returns>
        private async Task<bool> CanSeeScheduledAsync(int novelId, CancellationToken cancellationToken)
        {
            if (UserClaimsPrincipal.Identity?.IsAuthenticated != true)
            {
                return false;
            }

            var novel = await _context.Novels
                .AsNoTracking()
                .FirstOrDefaultAsync(n => n.NovelID == novelId, cancellationToken);

            return novel != null
                && (await _authorizationService.AuthorizeAsync(UserClaimsPrincipal, novel, NovelOperations.Update)).Succeeded;
        }
    }
}
