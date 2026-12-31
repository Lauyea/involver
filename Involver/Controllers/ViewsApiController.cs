using DataAccess.Data;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Services;
using Involver.Services.Shares;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 觀看數（Issue #357 方向 F）：文章、公告、創作、章節與個人頁由頁面上的 JS 在讀者停留一段時間後回報，
/// 不執行 JS 的爬蟲不會算進觀看數；User-Agent 像爬蟲的也不算
/// </summary>
/// <param name="viewRecordService">記錄觀看</param>
/// <param name="userManager">帳號管理</param>
/// <param name="achievementService">成就服務</param>
[AllowAnonymous]
[Route("api/v1/views")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class ViewsApiController(
    IViewRecordService viewRecordService,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService) : ControllerBase
{
    /// <summary>
    /// 識別同一個瀏覽工作階段的 cookie 名稱（一小時內重複觀看只算一次）
    /// </summary>
    public const string SessionCookieName = "ViewSession";

    /// <summary>
    /// 一次觀看
    /// </summary>
    public class ViewRequest
    {
        /// <summary>
        /// 對象類型：Article、Announcement、Novel、Episode 或 Profile（不分大小寫）
        /// </summary>
        public string ContentType { get; set; }

        /// <summary>
        /// 對象 ID；個人頁是會員 ID
        /// </summary>
        public string ContentId { get; set; }
    }

    /// <summary>
    /// 記錄一次觀看。會員第一次看某篇文章或某部創作時，順便檢查閱讀相關的成就
    /// </summary>
    /// <param name="request">觀看的對象</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>解鎖成就時 200 並回傳通知，否則 204（不透露是否有計算）；對象類型不認得時 400</returns>
    [AllowBannedMember("閱讀時自動送出的紀錄")]
    [MemberWriteGroup(MemberWriteGroup.Reading)]
    [HttpPost]
    public async Task<IActionResult> CreateViewAsync([FromBody] ViewRequest request, CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.ContentId)
            || int.TryParse(request.ContentType, out _)
            || !Enum.TryParse<ViewTargetType>(request.ContentType, ignoreCase: true, out var type)
            || !Enum.IsDefined(type))
        {
            return BadRequest();
        }

        if (ShareTrackingService.IsLikelyBot(Request.Headers.UserAgent.ToString()))
        {
            return NoContent();
        }

        var userId = userManager.GetUserId(User);
        var counted = await viewRecordService.RecordAsync(type, request.ContentId, userId, GetOrCreateSessionId(), cancellationToken);

        AchievementMetric? metric = type switch
        {
            ViewTargetType.Article => AchievementMetric.ArticlesRead,
            ViewTargetType.Novel => AchievementMetric.NovelsOpened,
            _ => null,
        };
        if (!counted || userId is null || metric is null)
        {
            return NoContent();
        }

        var toasts = await achievementService.EvaluateAsync(userId, [metric.Value], cancellationToken);
        return toasts.Count > 0 ? Ok(new { toasts }) : NoContent();
    }

    /// <summary>
    /// 讀取工作階段 cookie；沒有或不是 GUID 時建立一個並寫回 cookie（一天後到期）
    /// </summary>
    /// <returns>工作階段 ID，一律是 36 字的 GUID（格式 D）</returns>
    private string GetOrCreateSessionId()
    {
        // cookie 的值由瀏覽器送來，會寫進資料庫：只接受 GUID，並轉成固定格式
        if (Guid.TryParse(Request.Cookies[SessionCookieName], out var existingId))
        {
            return existingId.ToString("D");
        }

        var sessionId = Guid.NewGuid().ToString("D");
        Response.Cookies.Append(SessionCookieName, sessionId, new CookieOptions
        {
            Expires = DateTimeOffset.Now.AddDays(1),
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = true,
        });
        return sessionId;
    }
}
