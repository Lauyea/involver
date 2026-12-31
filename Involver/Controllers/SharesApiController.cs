using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ShareModel;

using Involver.Common;
using Involver.Services;
using Involver.Services.Shares;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers
{
    /// <summary>
    /// 分享：記錄分享與從分享連結進來的讀者（Issue #298），會員分享時完成每週任務「分享作品或投票」。
    /// 分享不給獎勵，也不記錄分享者是誰
    /// </summary>
    [AllowAnonymous]
    [MemberWriteGroup(MemberWriteGroup.Reading)]
    [Route("api/shares")]
    [ApiController]
    [AutoValidateAntiforgeryToken]
    public class SharesApiController(
        UserManager<InvolverUser> userManager,
        IMissionService missionService,
        ShareTrackingService shareTracking) : ControllerBase
    {
        /// <summary>
        /// 分享或造訪的目標
        /// </summary>
        public class ShareRequest
        {
            /// <summary>
            /// 內容 ID
            /// </summary>
            public int ContentId { get; set; }

            /// <summary>
            /// 內容類型：Novel、Episode 或 Article（不分大小寫）
            /// </summary>
            public string ContentType { get; set; }

            /// <summary>
            /// 章節裡的投票 ID；分享整個內容時不填
            /// </summary>
            public int? VotingId { get; set; }

            /// <summary>
            /// 分享的方式：CopyLink 或 WebShare（不分大小寫）；沒填時當成複製連結
            /// </summary>
            public string Method { get; set; }
        }

        /// <summary>
        /// 記錄一次分享；會員分享時完成每週任務
        /// </summary>
        /// <param name="shareRequest">分享的目標與方式</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>完成任務時附上提示文字與任務頁網址</returns>
        [HttpPost]
        public async Task<IActionResult> PostShareAsync([FromBody] ShareRequest shareRequest, CancellationToken cancellationToken)
        {
            if (!TryGetTarget(shareRequest, out var target))
            {
                return BadRequest();
            }

            var method = Enum.TryParse<ShareMethod>(shareRequest.Method, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                ? parsed
                : ShareMethod.CopyLink;
            var userId = userManager.GetUserId(User);
            var recorded = await shareTracking.RecordShareAsync(target, method, isMember: userId != null, cancellationToken);

            string missionMessage = null;
            string missionUrl = null;
            // 分享公開的內容才算完成任務。任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            if (recorded && userId != null && await missionService.CompleteAsync(userId, MissionType.ShareCreation, cancellationToken))
            {
                missionMessage = MissionMessages.Completed(MissionType.ShareCreation);
                missionUrl = Url?.Page("/Profile/Achievements", pageHandler: null, values: new { area = "Identity" }, protocol: null, host: null, fragment: MissionMessages.Fragment);
            }

            return Ok(new { MissionMessage = missionMessage, MissionUrl = missionUrl });
        }

        /// <summary>
        /// 記錄一位從分享連結（<c>?ref=share</c>）進來的讀者。由頁面的 JS 送出，所以不執行 JS 的爬蟲與預覽卡抓取程式不會算進來；
        /// User-Agent 像爬蟲的也不記錄。同一個訪客對同一份內容只記一次
        /// </summary>
        /// <param name="shareRequest">進來看的內容</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>一律回傳 204，不透露是否有記錄</returns>
        [AllowBannedMember("閱讀時自動送出的紀錄")]
        [HttpPost("visits")]
        public async Task<IActionResult> PostVisitAsync([FromBody] ShareRequest shareRequest, CancellationToken cancellationToken)
        {
            if (!TryGetTarget(shareRequest, out var target))
            {
                return BadRequest();
            }

            if (ShareTrackingService.IsLikelyBot(Request.Headers.UserAgent.ToString()))
            {
                return NoContent();
            }

            var userId = userManager.GetUserId(User);
            var visitorKey = userId ?? AnonymousRateLimiter.GetClientKey(HttpContext);
            await shareTracking.RecordVisitAsync(target, visitorKey, isMember: userId != null, cancellationToken);
            return NoContent();
        }

        /// <summary>
        /// 把請求轉成分享的目標；內容類型不認得或 ID 不合理時回傳 false
        /// </summary>
        /// <param name="request">請求</param>
        /// <param name="target">分享的目標</param>
        /// <returns>可以轉換時為 true</returns>
        private static bool TryGetTarget(ShareRequest request, out ShareTarget target)
        {
            target = default;
            if (request == null
                || request.ContentId <= 0
                || request.VotingId <= 0
                || !Enum.TryParse<ShareContentType>(request.ContentType, ignoreCase: true, out var contentType)
                || !Enum.IsDefined(contentType)
                || int.TryParse(request.ContentType, out _))
            {
                return false;
            }

            target = new ShareTarget(contentType, request.ContentId, request.VotingId);
            return true;
        }
    }
}
