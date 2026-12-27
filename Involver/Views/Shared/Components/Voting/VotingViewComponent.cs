using DataAccess.Data;

using Involver.Data;
using Involver.Services.Profiles;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Involver.Views.Shared.Components.Voting
{
    public class VotingViewComponent : ViewComponent
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<InvolverUser> _userManager;

        public VotingViewComponent(ApplicationDbContext context, UserManager<InvolverUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        /// <summary>
        /// 產生章節的投票區與投票對話框
        /// </summary>
        /// <param name="episodeId">章節 ID</param>
        /// <param name="canCreateVoting">目前的使用者能不能新增投票（章節作者）</param>
        /// <param name="hasEpisodeVoting">這一章現在有沒有章節投票；沒有時不顯示投票區（Issue #426）</param>
        /// <param name="hasCommentVoting">這一章現在有沒有評論投票；兩種都沒有時，載入頁面不呼叫 API</param>
        public async Task<IViewComponentResult> InvokeAsync(int episodeId, bool canCreateVoting, bool hasEpisodeVoting, bool hasCommentVoting)
        {
            var votingViewModel = new VotingViewModel
            {
                EpisodeId = episodeId,
                CanCreateVoting = canCreateVoting,
                HasEpisodeVoting = hasEpisodeVoting,
                HasCommentVoting = hasCommentVoting,
                IsProfessional = false, // Default to false
                IsAuthenticated = User.Identity?.IsAuthenticated == true,
                ReturnPath = Url.Page("/Episodes/Details", new { id = episodeId }),
                LoginUrl = Url.Page("/Account/Login", new { area = "Identity" }),
                RegisterUrl = Url.Page("/Account/Register", new { area = "Identity" }),
                SignUpBonus = ProfileSetupService.SignUpBonus,
            };

            // 分享投票時，分享文字帶上作品與章節的標題（Issue #298）
            var titles = await _context.Episodes
                .Where(e => e.EpisodeID == episodeId)
                .Select(e => new { e.Title, NovelTitle = e.Novel!.Title })
                .AsNoTracking()
                .FirstOrDefaultAsync(HttpContext.RequestAborted);
            votingViewModel.EpisodeTitle = titles?.Title ?? string.Empty;
            votingViewModel.NovelTitle = titles?.NovelTitle ?? string.Empty;

            // 特約作家才能選自由投票，只有新增投票的表單會用到
            if (canCreateVoting && votingViewModel.IsAuthenticated)
            {
                var userId = _userManager.GetUserId(User as ClaimsPrincipal);
                var profile = await _context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == userId);
                if (profile != null && profile.Professional)
                {
                    votingViewModel.IsProfessional = true;
                }
            }

            return View(votingViewModel);
        }
    }

    public class VotingViewModel
    {
        public int EpisodeId { get; set; }
        public bool IsProfessional { get; set; }
        public bool CanCreateVoting { get; set; }

        /// <summary>
        /// 這一章現在有沒有章節投票；沒有時不顯示投票區（Issue #426）
        /// </summary>
        public bool HasEpisodeVoting { get; set; }

        /// <summary>
        /// 這一章現在有沒有評論投票
        /// </summary>
        public bool HasCommentVoting { get; set; }

        /// <summary>
        /// 是否已登入；未登入時按下投票改成顯示登入與註冊的引導（Issue #296）
        /// </summary>
        public bool IsAuthenticated { get; set; }

        /// <summary>
        /// 登入後要回到的章節頁網址（不含錨點，錨點由前端依投票補上）
        /// </summary>
        public string ReturnPath { get; set; }

        /// <summary>
        /// 登入頁網址
        /// </summary>
        public string LoginUrl { get; set; }

        /// <summary>
        /// 註冊頁網址
        /// </summary>
        public string RegisterUrl { get; set; }

        /// <summary>
        /// 註冊送的虛擬 In 幣，顯示在登入引導裡
        /// </summary>
        public decimal SignUpBonus { get; set; }

        /// <summary>
        /// 作品標題，放進分享投票的預設文字（Issue #298）
        /// </summary>
        public string NovelTitle { get; set; }

        /// <summary>
        /// 章節標題，放進分享投票的預設文字（Issue #298）
        /// </summary>
        public string EpisodeTitle { get; set; }
    }

    /// <summary>
    /// 投票卡片的 ViewModel：投票區與投票對話框各放一份
    /// </summary>
    /// <param name="Source">Vue 裡要顯示的投票陣列名稱</param>
    /// <param name="IdPrefix">元素 id 的前綴，同一場投票同時出現在兩邊時 id 不重複；投票區沒有前綴，網址的 #voting-編號 才找得到</param>
    /// <param name="Voting">投票區的資料</param>
    public sealed record VotingCardViewModel(string Source, string IdPrefix, VotingViewModel Voting);
}
