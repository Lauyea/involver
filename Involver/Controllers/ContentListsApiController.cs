using System.ComponentModel.DataAnnotations;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.Recommendation;

using Involver.Common;
using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 清單（Issue #286）：稍後觀看與自訂清單。只有擁有者能修改；別人的私人清單一律回 404
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1/lists")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class ContentListsApiController(
    IContentListService contentListService,
    UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 新增或修改清單的內容
    /// </summary>
    public class ListRequest
    {
        /// <summary>清單名稱</summary>
        [Required(ErrorMessage = "請輸入清單名稱")]
        [StringLength(Parameters.ArticleTitleLength, ErrorMessage = "清單名稱最多 {1} 個字")]
        public string Title { get; set; }

        /// <summary>說明（純文字）</summary>
        [StringLength(Parameters.ContentListDescriptionLength, ErrorMessage = "說明最多 {1} 個字")]
        public string Description { get; set; }

        /// <summary>公開設定</summary>
        [EnumDataType(typeof(ContentListVisibility))]
        public ContentListVisibility Visibility { get; set; } = ContentListVisibility.Private;
    }

    /// <summary>
    /// 要加入清單的作品
    /// </summary>
    public class ItemRequest
    {
        /// <summary>作品類型</summary>
        [Required]
        [EnumDataType(typeof(RecommendationContentType))]
        public RecommendationContentType? ContentType { get; set; }

        /// <summary>作品 ID</summary>
        [Range(1, int.MaxValue)]
        public int ContentId { get; set; }
    }

    /// <summary>
    /// 新的順序
    /// </summary>
    public class ReorderRequest
    {
        /// <summary>清單項目 ID，依新的順序</summary>
        [Required]
        public List<int> ItemIds { get; set; } = [];
    }

    /// <summary>
    /// 「加入清單」對話框：目前使用者的稍後觀看與自訂清單，以及作品是否已經在裡面
    /// </summary>
    /// <param name="contentType">作品類型</param>
    /// <param name="contentId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單</returns>
    [HttpGet]
    public async Task<IActionResult> GetListsAsync(
        [FromQuery, Required] RecommendationContentType? contentType,
        [FromQuery, Range(1, int.MaxValue)] int contentId,
        CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var lists = await contentListService.GetMembershipsAsync(userId, contentType!.Value, contentId, cancellationToken);
        return Ok(lists.Select(l => new
        {
            listId = l.ListId,
            kind = l.Kind.ToString(),
            title = l.Title,
            isPublic = l.Visibility == ContentListVisibility.Public,
            itemId = l.ItemId,
        }));
    }

    /// <summary>
    /// 新增自訂清單
    /// </summary>
    /// <param name="request">名稱、說明與公開設定</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新的清單</returns>
    [MemberWriteGroup(MemberWriteGroup.Publish)]
    [HttpPost]
    public async Task<IActionResult> CreateListAsync([FromBody] ListRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.CreateAsync(userId, ToInput(request), cancellationToken);
        if (!result.Succeeded)
        {
            return ToActionResult(result);
        }

        return Created($"/Lists/{result.Id}", new
        {
            listId = result.Id,
            kind = ContentListKind.Custom.ToString(),
            title = request.Title.Trim(),
            isPublic = request.Visibility == ContentListVisibility.Public,
            itemId = (int?)null,
        });
    }

    /// <summary>
    /// 修改自訂清單的名稱、說明與公開設定
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="request">名稱、說明與公開設定</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateListAsync(int id, [FromBody] ListRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        return ToActionResult(await contentListService.UpdateAsync(userId, id, ToInput(request), cancellationToken));
    }

    /// <summary>
    /// 刪除自訂清單；稍後觀看不能刪除
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteListAsync(int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        return ToActionResult(await contentListService.DeleteAsync(userId, id, cancellationToken));
    }

    /// <summary>
    /// 復原期限內刪除的自訂清單；已經復原過時也回傳成功
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；不是自己的清單或超過期限時 404</returns>
    [HttpPost("{id:int}/restore")]
    public async Task<IActionResult> RestoreListAsync(int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.RestoreAsync(userId, id, cancellationToken);
        return result.Succeeded ? Ok(new { listId = result.Id }) : ToActionResult(result);
    }

    /// <summary>
    /// 把作品加入清單（排在最後）；已經在清單裡時回傳原本的項目
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="request">作品</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單與項目 ID</returns>
    [HttpPost("{id:int}/items")]
    public async Task<IActionResult> AddItemAsync(int id, [FromBody] ItemRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.AddItemAsync(userId, id, request.ContentType!.Value, request.ContentId, cancellationToken);
        return result.Succeeded ? Ok(new { listId = id, itemId = result.Id }) : ToActionResult(result);
    }

    /// <summary>
    /// 把作品加入稍後觀看；第一次使用時建立稍後觀看（作品卡片與對話框在還沒有清單 ID 時使用）
    /// </summary>
    /// <param name="request">作品</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單與項目 ID</returns>
    [AllowBannedMember("只影響自己")]
    [HttpPost("watch-later/items")]
    public async Task<IActionResult> AddWatchLaterItemAsync([FromBody] ItemRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.AddWatchLaterItemAsync(userId, request.ContentType!.Value, request.ContentId, cancellationToken);
        return result.Succeeded ? Ok(new { listId = result.ListId, itemId = result.Id }) : ToActionResult(result);
    }

    /// <summary>
    /// 把作品移出清單；已經不在時也回傳成功
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="itemId">清單項目 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("{id:int}/items/{itemId:int}")]
    public async Task<IActionResult> RemoveItemAsync(int id, int itemId, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        return ToActionResult(await contentListService.RemoveItemAsync(userId, id, itemId, cancellationToken));
    }

    /// <summary>
    /// 送出新的順序
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="request">清單項目 ID，依新的順序</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    [HttpPut("{id:int}/items")]
    public async Task<IActionResult> ReorderItemsAsync(int id, [FromBody] ReorderRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        return ToActionResult(await contentListService.ReorderAsync(userId, id, request.ItemIds, cancellationToken));
    }

    /// <summary>
    /// 稍後觀看的「移除已觀看」
    /// </summary>
    /// <param name="id">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>移除的作品數與清單項目 ID（前端用來移除畫面上的作品並提供復原）</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("{id:int}/watched-items")]
    public async Task<IActionResult> RemoveWatchedItemsAsync(int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await contentListService.RemoveWatchedAsync(userId, id, cancellationToken);
        return result.Succeeded
            ? Ok(new { removed = result.Count, itemIds = result.ItemIds ?? [] })
            : ToActionResult(result);
    }

    /// <summary>
    /// 把 API 的內容轉成服務的輸入
    /// </summary>
    /// <param name="request">API 的內容</param>
    /// <returns>服務的輸入</returns>
    private static ContentListInput ToInput(ListRequest request) => new()
    {
        Title = request.Title,
        Description = request.Description,
        Visibility = request.Visibility,
    };

    /// <summary>
    /// 把服務的結果轉成 HTTP 回應
    /// </summary>
    /// <param name="result">服務的結果</param>
    /// <returns>HTTP 回應</returns>
    private IActionResult ToActionResult(ContentListCommandResult result) => result.Status switch
    {
        ContentListCommandStatus.Succeeded => NoContent(),
        ContentListCommandStatus.NotFound => NotFound(),
        ContentListCommandStatus.Forbidden => Forbid(),
        ContentListCommandStatus.LimitReached => Conflict(new { error = result.Error }),
        _ => BadRequest(new { error = result.Error }),
    };
}
