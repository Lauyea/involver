using DataAccess.Data;
using DataAccess.Models.Recommendation;

using Involver.Common;
using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 喜歡／取消喜歡文章與小說（Issue #286）。PUT 與 DELETE 都可以重複呼叫，連點也不會出錯。
/// 公告、意見回饋、已刪除或被封鎖的作品不能按喜歡（404）
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class LikesApiController(
    IContentListService contentListService,
    UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 喜歡文章
    /// </summary>
    /// <param name="id">文章 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>喜歡後的狀態</returns>
    [HttpPut("articles/{id:int}/like")]
    public Task<IActionResult> LikeArticleAsync(int id, CancellationToken cancellationToken) =>
        LikeAsync(RecommendationContentType.Article, id, cancellationToken);

    /// <summary>
    /// 取消喜歡文章
    /// </summary>
    /// <param name="id">文章 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>取消後的狀態</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("articles/{id:int}/like")]
    public Task<IActionResult> UnlikeArticleAsync(int id, CancellationToken cancellationToken) =>
        UnlikeAsync(RecommendationContentType.Article, id, cancellationToken);

    /// <summary>
    /// 喜歡小說
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>喜歡後的狀態</returns>
    [HttpPut("novels/{id:int}/like")]
    public Task<IActionResult> LikeNovelAsync(int id, CancellationToken cancellationToken) =>
        LikeAsync(RecommendationContentType.Novel, id, cancellationToken);

    /// <summary>
    /// 取消喜歡小說
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>取消後的狀態</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("novels/{id:int}/like")]
    public Task<IActionResult> UnlikeNovelAsync(int id, CancellationToken cancellationToken) =>
        UnlikeAsync(RecommendationContentType.Novel, id, cancellationToken);

    /// <summary>
    /// 喜歡作品
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="id">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>喜歡後的狀態；不能按喜歡的作品回 404</returns>
    private async Task<IActionResult> LikeAsync(RecommendationContentType type, int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.LikeAsync(userId, type, id, cancellationToken);
        return result.Succeeded ? Ok(new { liked = true }) : NotFound();
    }

    /// <summary>
    /// 取消喜歡作品
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="id">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>取消後的狀態</returns>
    private async Task<IActionResult> UnlikeAsync(RecommendationContentType type, int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        await contentListService.UnlikeAsync(userId, type, id, cancellationToken);
        return Ok(new { liked = false });
    }
}
