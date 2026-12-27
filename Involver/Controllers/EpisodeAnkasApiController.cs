#nullable enable

using DataAccess.Data;

using Involver.Models.ViewModels.Api;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 章節裡的安價列表（Issue #420），唯讀
/// </summary>
/// <param name="ankaService">安價服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1/episodes/{episodeId:int}/ankas")]
[ApiController]
public class EpisodeAnkasApiController(IAnkaService ankaService, UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 取得一章裡所有開放過安價的留言，以及作者最新的評論
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>安價列表；章節不存在或還沒發布時 404</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<EpisodeAnkaListDto>> GetEpisodeAnkasAsync(int episodeId, CancellationToken cancellationToken)
    {
        var ankas = await ankaService.GetEpisodeAnkasAsync(episodeId, userManager.GetUserId(User), cancellationToken);
        return ankas == null ? NotFound() : ankas;
    }
}
