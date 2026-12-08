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

        public async Task<IViewComponentResult> InvokeAsync(int episodeId, bool canCreateVoting)
        {
            var votingViewModel = new VotingViewModel
            {
                EpisodeId = episodeId,
                CanCreateVoting = canCreateVoting,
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

            if (votingViewModel.IsAuthenticated)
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
}
