#nullable enable

using DataAccess.Data;

using Involver.Extensions;
using Involver.Models.ViewModels.Api;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 章節裡的安價與投票列表（Issue #420、#426），唯讀
/// </summary>
/// <param name="ankaService">安價服務</param>
/// <param name="votingSummaryService">投票摘要服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1/episodes/{episodeId:int}/ankas")]
[ApiController]
public class EpisodeAnkasApiController(IAnkaService ankaService, IVotingSummaryService votingSummaryService, UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 取得一章裡所有開放過安價的留言與投票，以及作者最新的評論
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>安價與投票列表；章節不存在，或目前的使用者看不到時 404</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<EpisodeAnkaListDto>> GetEpisodeAnkasAsync(int episodeId, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        var list = await ankaService.GetEpisodeAnkasAsync(episodeId, User.ToContentViewer(userId), cancellationToken);
        if (list == null)
        {
            return NotFound();
        }

        list.Votings = await votingSummaryService.GetByEpisodeAsync(episodeId, userId, cancellationToken);
        return list;
    }
}
