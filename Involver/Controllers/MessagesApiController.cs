using System.ComponentModel.DataAnnotations;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Services;

using Involver.Authorization.Message;
using Involver.Common;
using Involver.Extensions;
using Involver.Helpers; // Add this using for TimePeriodHelper
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Controllers;

[Route("api/v1/messages")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class MessagesApiController(
    ApplicationDbContext context,
    IAuthorizationService authorizationService,
    UserManager<InvolverUser> userManager,
    INotificationSetter notificationSetter,
    IAchievementService achievementService,
    IMissionService missionService,
    ICoreReaderService coreReaderService,
    IAnkaService ankaService,
    ILogger<MessagesApiController> logger) : ControllerBase
{
    /// <summary>
    /// 取得回覆列表的路由名稱，新增回覆後的 Location 標頭用
    /// </summary>
    private const string GetMessagesRouteName = "GetMessages";

    /// <summary>
    /// 新增與編輯回覆的請求大小上限。UTF-8 一個字元最多 3 個位元組，再加上其他欄位；
    /// 多留一些空間，只超過一點的內容才會收到長度的說明
    /// </summary>
    private const long MaxRequestBytes = (Parameters.MessageLength * 3) + 64_000;

    /// <summary>
    /// 回覆太長時給使用者看的說明，{1} 是字數上限（格式和 <see cref="StringLengthAttribute"/> 相同）。畫面上回覆叫做「留言」
    /// </summary>
    private const string ContentTooLongFormat = "留言最多 {1} 個字（&、<、> 這些符號會多算幾個字），請縮短後再送出。";

    /// <summary>
    /// 取得評論底下的一段回覆，由舊到新排列；回覆者是作品所屬系列的核心讀者時附上標記文字。
    /// 不帶條件時是最新的一段，用回覆 ID 往前或往後取，新增或刪除回覆時不會重複或漏掉。
    /// 每次的則數由伺服器決定，總數與前後還有幾則放在 X-Pagination 標頭
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="beforeId">取這則回覆之前（較早）的回覆</param>
    /// <param name="afterId">取這則回覆之後（較新）的回覆</param>
    /// <param name="focusId">取這則回覆與它前後的回覆；回覆不存在時和不帶條件相同</param>
    /// <param name="ankaOnly">只取安價，作者過濾安價時用；X-Pagination 的數字也只算安價</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回覆；評論不存在，或目前的使用者看不到它所在的作品時 404</returns>
    [HttpGet("ByComment/{commentId}", Name = GetMessagesRouteName)]
    [AllowAnonymous]
    public async Task<ActionResult<IEnumerable<object>>> GetMessagesAsync(int commentId, [FromQuery] int? beforeId = null, [FromQuery] int? afterId = null, [FromQuery] int? focusId = null, [FromQuery] bool ankaOnly = false, CancellationToken cancellationToken = default)
    {
        var currentUserId = userManager.GetUserId(User);
        var comment = await context.Comments
            .WhereReadable(User.ToContentViewer(currentUserId), DateTime.UtcNow)
            .Where(c => c.CommentID == commentId)
            .Select(c => new { c.ProfileID, c.AnkaDeadline, c.AnkaDrawnAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (comment == null)
        {
            return NotFound();
        }

        var isReadOnly = !await CanReplyAsync(commentId, currentUserId, cancellationToken);

        // 安價截止後不能編輯或刪除（Issue #403）
        var isAnkaClosed = comment.AnkaDeadline != null && comment.AnkaDeadline <= ankaService.Now;
        // 作者過濾安價時要載入全部才能抽選，一次多取一些
        var isReviewing = isAnkaClosed && comment.AnkaDrawnAt == null && comment.ProfileID == currentUserId;
        var pageSize = isReviewing ? Parameters.AnkaReviewPageSize : Parameters.MessagePageSize;

        var query = context.Messages.Where(m => m.CommentID == commentId && (!ankaOnly || m.IsAnka));
        var messageIds = await GetPageIdsAsync(query, beforeId, afterId, focusId, pageSize, cancellationToken);

        // 未登入時用空字串比對（沒有這個會員），不會比到按讚者
        var viewerId = currentUserId ?? string.Empty;
        // 按讚數在資料庫端計算，不載入每一筆按讚
        var rows = await context.Messages
            .Where(m => messageIds.Contains(m.MessageID))
            .OrderBy(m => m.MessageID)
            .Select(m => new
            {
                Message = m,
                m.Profile.UserName,
                m.Profile.ImageUrl,
                AgreesCount = m.Agrees.Count,
                IsAgreedByCurrentUser = m.Agrees.Any(a => a.ProfileID == viewerId)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 這一段是空的時候，從要求的位置算前後還有幾則
        var firstId = rows.Count > 0 ? rows[0].Message.MessageID : beforeId ?? afterId + 1 ?? 0;
        var counts = await query
            .GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Earlier = g.Count(m => m.MessageID < firstId) })
            .FirstOrDefaultAsync(cancellationToken);
        var totalCount = counts?.Total ?? 0;
        var earlierCount = counts?.Earlier ?? 0;
        Response.Headers.Append("X-Pagination", JsonSerializer.Serialize(new
        {
            TotalCount = totalCount,
            EarlierCount = earlierCount,
            LaterCount = Math.Max(0, totalCount - earlierCount - rows.Count)
        }));

        var userIds = rows.Select(r => r.Message.ProfileID).Distinct().ToList();

        // 和評論一樣，標示作品所屬系列的核心讀者（Issue #340）
        var seriesId = await coreReaderService.GetSeriesIdOfCommentAsync(commentId, cancellationToken);
        var coreReaderLabel = seriesId == null ? null : await coreReaderService.GetLabelAsync(seriesId.Value, cancellationToken);
        var coreReaderIds = coreReaderLabel == null
            ? []
            : await coreReaderService.FilterCoreReadersAsync(seriesId!.Value, userIds, cancellationToken);

        // 抽選後替採用的安價編號：從全部採用的安價算，和目前取到哪一段無關
        var ankaNumbers = comment.AnkaDrawnAt == null
            ? []
            : await ankaService.GetAdoptedNumbersAsync(commentId, cancellationToken);

        var result = new List<object>();

        foreach (var row in rows)
        {
            var message = row.Message;
            var isLocked = message.IsAnka && isAnkaClosed;
            // 被封鎖的回覆不能編輯，本人也不能刪除，否則處理違規時沒有內容可以看
            var canUpdate = !isLocked && !isReadOnly && !message.Block && (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Update)).Succeeded;
            var canDelete = !isLocked && CanDeleteBlocked(message) && (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete)).Succeeded;
            var canBlock = (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Block)).Succeeded;

            result.Add(new
            {
                message.MessageID,
                message.ProfileID,
                Content = CustomHtmlSanitizer.SanitizeHtml(message.Content),
                message.UpdateTime,
                UpdateTimeRelative = TimePeriodHelper.Get(message.UpdateTime),
                Profile = new
                {
                    row.UserName,
                    ImageUrl = ImagePlaceholder.AvatarOrDefault(row.ImageUrl, message.ProfileID)
                },
                CoreReaderLabel = coreReaderIds.Contains(message.ProfileID) ? coreReaderLabel : null,
                row.AgreesCount,
                row.IsAgreedByCurrentUser,
                CanUpdate = canUpdate,
                CanDelete = canDelete,
                CanBlock = canBlock,
                IsBlocked = message.Block,
                message.IsAnka,
                message.IsAnkaAdopted,
                message.AnkaReviewNote,
                message.IsAnkaDrawn,
                AnkaNumber = ankaNumbers.TryGetValue(message.MessageID, out var number) ? number : (int?)null
            });
        }

        return result;
    }

    /// <summary>
    /// 找出一段回覆的 ID，最多 <paramref name="pageSize"/> 則
    /// </summary>
    /// <param name="query">評論底下的回覆</param>
    /// <param name="beforeId">取這則回覆之前的回覆</param>
    /// <param name="afterId">取這則回覆之後的回覆</param>
    /// <param name="focusId">取這則回覆與它前後的回覆</param>
    /// <param name="pageSize">最多幾則</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回覆 ID，沒有照順序</returns>
    private static async Task<List<int>> GetPageIdsAsync(IQueryable<Message> query, int? beforeId, int? afterId, int? focusId, int pageSize, CancellationToken cancellationToken)
    {
        var ids = query.Select(m => m.MessageID);

        if (focusId != null && await ids.AnyAsync(id => id == focusId, cancellationToken))
        {
            // 前後各一半；後面不夠時由前面補滿
            var later = await ids.Where(id => id > focusId).OrderBy(id => id).Take((pageSize - 1) / 2).ToListAsync(cancellationToken);
            var earlier = await ids.Where(id => id <= focusId).OrderByDescending(id => id).Take(pageSize - later.Count).ToListAsync(cancellationToken);
            return [.. earlier, .. later];
        }

        if (beforeId != null)
        {
            ids = ids.Where(id => id < beforeId);
        }

        if (afterId != null)
        {
            return await ids.Where(id => id > afterId).OrderBy(id => id).Take(pageSize).ToListAsync(cancellationToken);
        }

        return await ids.OrderByDescending(id => id).Take(pageSize).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 新增回覆的請求內容
    /// </summary>
    public class MessageCreateDto
    {
        /// <summary>
        /// 回覆的評論 ID
        /// </summary>
        public int CommentId { get; set; }

        /// <summary>
        /// 回覆內容（純文字）
        /// </summary>
        [StringLength(Parameters.MessageLength, ErrorMessage = ContentTooLongFormat)]
        public string Content { get; set; }

        /// <summary>
        /// 讀者把這則回覆標記為安價（Issue #403）
        /// </summary>
        public bool IsAnka { get; set; }
    }

    // POST: api/MessagesApi
    /// <summary>
    /// 新增回覆，並通知評論者與之前留言過的人
    /// </summary>
    /// <param name="messageDto">評論 ID、內容與是否為安價</param>
    /// <param name="cancellationToken">取消權杖；回覆存檔後就不再使用，通知要送完</param>
    /// <returns>新增的回覆</returns>
    [MemberWriteGroup(MemberWriteGroup.Publish)]
    [HttpPost]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<object>> CreateMessageAsync(MessageCreateDto messageDto, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(messageDto.Content))
        {
            return BadRequest("Content cannot be empty.");
        }

        var user = await userManager.GetUserAsync(User);
        if (user == null)
        {
            return Unauthorized();
        }

        // 只能回覆公開作品裡沒有被封鎖的評論；只有成員能發言的作品只有成員可以（Issue #396），排定中的章節只有作者可以
        if (!await CanReplyAsync(messageDto.CommentId, user.Id, cancellationToken))
        {
            return CommentNotFound();
        }

        // 消毒會跳脫特殊字元，長度可能比送出的長，存檔前再檢查一次
        var sanitizedContent = CustomHtmlSanitizer.SanitizeHtml(messageDto.Content);
        if (sanitizedContent.Length > Parameters.MessageLength)
        {
            return ContentTooLong();
        }

        var message = new Message
        {
            ProfileID = userManager.GetUserId(User),
            CommentID = messageDto.CommentId,
            Content = sanitizedContent,
            UpdateTime = DateTime.Now,
            IsAnka = messageDto.IsAnka
        };

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 安價：還在開放期間、不是作者、每人一則（Issue #403）。鎖住評論再檢查並存檔，截止或抽選之後就不會再多出安價
        await using var transaction = message.IsAnka
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (message.IsAnka)
        {
            if (!await context.LockCommentAsync(message.CommentID, cancellationToken))
            {
                return CommentNotFound();
            }

            var check = await ankaService.CanSubmitAsync(message.CommentID, user.Id, cancellationToken);
            if (!check.Succeeded)
            {
                return check.ToActionResult(this);
            }
        }

        context.Messages.Add(message);
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        // 通知評論者與之前留言過的人；網址由 NotificationSetter 依評論所在的頁面組出。
        // 回覆已經存檔，從這裡開始不因讀者離開而中斷，通知失敗也只記錄
        await context.TryFollowUpAsync(logger, "Reply notification", message.MessageID,
            token => notificationSetter.ForReplyAsync(message, token), CancellationToken.None);

        // Reload the message to include related entities for the response
        var createdMessage = await context.Messages
            .Include(m => m.Profile)
            .FirstOrDefaultAsync(m => m.MessageID == message.MessageID, CancellationToken.None);

        var result = new
        {
            createdMessage.MessageID,
            createdMessage.ProfileID,
            createdMessage.Content,
            createdMessage.UpdateTime,
            UpdateTimeRelative = TimePeriodHelper.Get(createdMessage.UpdateTime),
            Profile = new
            {
                createdMessage.Profile.UserName,
                ImageUrl = ImagePlaceholder.AvatarOrDefault(createdMessage.Profile.ImageUrl, createdMessage.ProfileID)
            },
            CoreReaderLabel = await GetCoreReaderLabelAsync(createdMessage.CommentID, createdMessage.ProfileID, CancellationToken.None),
            AgreesCount = 0,
            IsAgreedByCurrentUser = false, // A newly created message won't be agreed by the creator yet
            CanUpdate = true, // Creator can always update
            CanDelete = true, // Creator can always delete
            CanBlock = (await authorizationService.AuthorizeAsync(User, createdMessage, MessageOperations.Block)).Succeeded,
            IsBlocked = false,
            createdMessage.IsAnka,
            createdMessage.IsAnkaAdopted,
            createdMessage.AnkaReviewNote,
            createdMessage.IsAnkaDrawn,
            AnkaNumber = (int?)null
        };

        return CreatedAtRoute(GetMessagesRouteName, new { commentId = createdMessage.CommentID }, result);
    }

    /// <summary>
    /// 能不能回覆這則評論：評論沒有被封鎖，所在的作品也能發言
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="profileId">回覆的人；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以回覆時為 true</returns>
    private Task<bool> CanReplyAsync(int commentId, string profileId, CancellationToken cancellationToken)
    {
        return context.Comments
            .WhereCommentable(profileId, DateTime.UtcNow)
            .AnyAsync(c => c.CommentID == commentId, cancellationToken);
    }

    /// <summary>
    /// 目前的使用者能不能贊同這則評論底下的回覆：評論沒有被封鎖，所在的作品也能互動
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以互動時為 true</returns>
    private Task<bool> CanInteractAsync(int commentId, CancellationToken cancellationToken)
    {
        return context.Comments
            .WhereInteractable(userManager.GetUserId(User), DateTime.UtcNow)
            .AnyAsync(c => c.CommentID == commentId, cancellationToken);
    }

    /// <summary>
    /// 被封鎖的回覆要留著處理違規與申訴，本人不能刪除，只有回覆管理員可以
    /// </summary>
    /// <param name="message">回覆</param>
    /// <returns>沒有被封鎖，或目前的使用者是回覆管理員時為 true</returns>
    private bool CanDeleteBlocked(Message message)
    {
        return !message.Block || User.IsInRole(Messages.MessageAdministratorsRole);
    }

    /// <summary>
    /// 鎖住安價所在的評論，再檢查安價是不是已經截止。要在交易裡呼叫，並在同一個交易存檔，
    /// 截止與抽選才不會插在檢查和存檔之間。一般的回覆不受截止影響，不必鎖
    /// </summary>
    /// <param name="message">要編輯或刪除的回覆</param>
    /// <param name="closedError">安價已經截止時給使用者看的說明</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以異動時為 null；安價已經截止時 400，評論剛剛被刪除（回覆也一起刪除）時 404</returns>
    private async Task<ActionResult> LockAndCheckAnkaAsync(Message message, string closedError, CancellationToken cancellationToken)
    {
        if (!message.IsAnka)
        {
            return null;
        }

        if (!await context.LockCommentAsync(message.CommentID, cancellationToken))
        {
            return NotFound();
        }

        return await ankaService.IsMessageLockedAsync(message, cancellationToken)
            ? BadRequest(new { error = closedError })
            : null;
    }

    /// <summary>
    /// 評論不存在，或目前的使用者不能回覆時的 404 回應
    /// </summary>
    /// <returns>帶有說明的 404</returns>
    private NotFoundObjectResult CommentNotFound()
    {
        return NotFound(new { error = "找不到這則評論，或目前不能回覆。" });
    }

    /// <summary>
    /// 回覆太長時的 400 回應
    /// </summary>
    /// <returns>帶有說明的 400</returns>
    private BadRequestObjectResult ContentTooLong()
    {
        return BadRequest(new { error = string.Format(ContentTooLongFormat, nameof(Message.Content), Parameters.MessageLength) });
    }

    /// <summary>
    /// 回覆者是評論所在作品系列的核心讀者時，回傳標記文字
    /// </summary>
    /// <param name="commentId">回覆所屬的評論</param>
    /// <param name="profileId">回覆者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>標記文字；不是核心讀者時為 null</returns>
    private async Task<string> GetCoreReaderLabelAsync(int commentId, string profileId, CancellationToken cancellationToken)
    {
        var seriesId = await coreReaderService.GetSeriesIdOfCommentAsync(commentId, cancellationToken);
        if (seriesId == null || !await coreReaderService.IsCoreReaderAsync(seriesId.Value, profileId, cancellationToken))
        {
            return null;
        }

        return await coreReaderService.GetLabelAsync(seriesId.Value, cancellationToken);
    }

    // POST: api/MessagesApi/5/agree
    /// <summary>
    /// 贊同或取消贊同回覆，第一次贊同時替回覆者與贊同者檢查成就
    /// </summary>
    /// <param name="id">回覆 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPost("{id}/agree")]
    [Authorize]
    public async Task<IActionResult> AgreeAsync(int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var message = await context.Messages
            .Include(m => m.Profile) // Needed for mission check
            .FirstOrDefaultAsync(m => m.MessageID == id, cancellationToken);

        if (message == null)
        {
            return NotFound();
        }

        // 只查自己那一筆，不載入這則回覆的全部 Agree
        var existingAgree = await context.Agrees
            .FirstOrDefaultAsync(a => a.MessageID == id && a.ProfileID == userId, cancellationToken);

        if (existingAgree != null)
        {
            // User has agreed, so disagree
            context.Agrees.Remove(existingAgree);
            await context.SaveChangesAsync(cancellationToken);

            return Ok(new { agreesCount = await CountAgreesAsync(id) });
        }

        // 收回不受限制；新的贊同只能給公開作品裡沒有被封鎖的回覆
        if (message.Block || !await CanInteractAsync(message.CommentID, cancellationToken))
        {
            return NotFound();
        }

        // User has not agreed, so agree
        var agree = new Agree
        {
            MessageID = id,
            ProfileID = userId,
            UpdateTime = DateTime.Now
        };
        context.Agrees.Add(agree);

        try
        {
            await context.SaveChangesAsync(cancellationToken); // Save the agree first to get accurate count
        }
        catch (DbUpdateException)
        {
            // 連點時另一個請求已經先按讚，Unique 索引擋下重複的那筆，結果仍是「已按讚」
            context.Entry(agree).State = EntityState.Detached;
            return Ok(new { agreesCount = await CountAgreesAsync(id) });
        }

        // Check missions only when a new agree is added
        // 按讚已經存檔，任務、成就與通知不因使用者離開頁面而中斷，失敗也只記錄：回報失敗的話，再按一次會變成收回
        await CheckMissionsAsync(message, userId, CancellationToken.None);

        // Check achievements for user
        List<Toast> userToasts = [];
        await context.TryFollowUpAsync(logger, "Agree given achievements", message.MessageID,
            async token => userToasts = await achievementService.EvaluateAsync(userId, [AchievementMetric.AgreesGiven], token), CancellationToken.None);

        return Ok(new { agreesCount = await CountAgreesAsync(id), Toasts = userToasts });
    }

    /// <summary>
    /// 計算回覆的按讚數
    /// </summary>
    /// <param name="messageId">MessageID</param>
    private Task<int> CountAgreesAsync(int messageId)
    {
        return context.Agrees.CountAsync(a => a.MessageID == messageId);
    }

    /// <summary>
    /// 贊同回覆後完成任務、檢查成就並通知回覆者；任何一項失敗只記錄
    /// </summary>
    /// <param name="message">被贊同的回覆</param>
    /// <param name="agreerId">贊同者的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖；按讚已經存檔，呼叫端傳 <see cref="CancellationToken.None"/></param>
    private async Task CheckMissionsAsync(Message message, string agreerId, CancellationToken cancellationToken)
    {
        string authorId = message.ProfileID;
        // Do not check missions if the user agrees their own message
        if (authorId == agreerId)
        {
            return;
        }

        if (!await context.Profiles.AnyAsync(p => p.ProfileID == authorId, cancellationToken))
        {
            return;
        }

        // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
        // 私人房間裡的贊同不算任務（Issue #396）
        await context.TryFollowUpAsync(logger, "BeAgreed mission", message.MessageID, async token =>
        {
            if (await context.Comments.WhereNotPrivate().AnyAsync(c => c.CommentID == message.CommentID, token))
            {
                await missionService.CompleteAsync(authorId, MissionType.BeAgreed, token);
            }
        }, cancellationToken);

        List<Toast> toasts = [];
        await context.TryFollowUpAsync(logger, "Agree received achievements", message.MessageID,
            async token => toasts = await achievementService.EvaluateAsync(authorId, AchievementTriggers.AgreeReceived, token), cancellationToken);

        // 通知留言者
        await context.TryFollowUpAsync(logger, "Agree notification", message.MessageID,
            token => notificationSetter.ForReplyAgreedAsync(message, agreerId, toasts, token), cancellationToken);
    }

    // DELETE: api/MessagesApi/5
    /// <summary>
    /// 刪除回覆，連同它收到的按讚
    /// </summary>
    /// <param name="id">回覆 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時為 204</returns>
    [AllowBannedMember("刪除自己的內容")]
    [HttpDelete("{id}")]
    [Authorize]
    public async Task<IActionResult> DeleteMessageAsync(int id, CancellationToken cancellationToken = default)
    {
        var message = await context.Messages.FindAsync([id], cancellationToken);
        if (message == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        if (!CanDeleteBlocked(message))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "這則回覆已被封鎖，不能刪除。" });
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 安價截止後不能刪除（管理員也一樣），違規內容改用封鎖（Issue #403）
        var ankaError = await LockAndCheckAnkaAsync(message, "安價截止後不能刪除，違規內容請用封鎖。", cancellationToken);
        if (ankaError != null)
        {
            return ankaError;
        }

        // Agrees 對回覆的 FK 是 NO ACTION，要先刪掉按讚，否則有人按過讚的回覆會刪除失敗
        await context.Agrees
            .Where(a => a.MessageID == id)
            .ExecuteDeleteAsync(cancellationToken);

        context.Messages.Remove(message);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// 編輯回覆的請求內容
    /// </summary>
    public class MessageUpdateDto
    {
        /// <summary>
        /// 新的回覆內容（純文字）
        /// </summary>
        [StringLength(Parameters.MessageLength, ErrorMessage = ContentTooLongFormat)]
        public string Content { get; set; }
    }

    // PUT: api/MessagesApi/5
    /// <summary>
    /// 編輯回覆
    /// </summary>
    /// <param name="id">回覆 ID</param>
    /// <param name="messageUpdateDto">新的內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>編輯後的回覆</returns>
    [HttpPut("{id}")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<object>> UpdateMessageAsync(int id, MessageUpdateDto messageUpdateDto, CancellationToken cancellationToken = default)
    {
        var message = await context.Messages
            .Include(m => m.Profile)
            .FirstOrDefaultAsync(m => m.MessageID == id, cancellationToken);

        if (message == null)
        {
            return NotFound();
        }

        // 和評論一樣，被封鎖的回覆不能編輯（管理員也一樣）
        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Update);
        if (!isAuthorized.Succeeded || message.Block)
        {
            return Forbid();
        }

        var userId = userManager.GetUserId(User);
        if (!await CanReplyAsync(message.CommentID, userId, cancellationToken))
        {
            return NotFound();
        }

        if (string.IsNullOrEmpty(messageUpdateDto.Content))
        {
            return BadRequest("Content cannot be empty.");
        }

        var sanitizedContent = CustomHtmlSanitizer.SanitizeHtml(messageUpdateDto.Content);
        if (sanitizedContent.Length > Parameters.MessageLength)
        {
            return ContentTooLong();
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 安價截止後不能編輯（Issue #403）
        var ankaError = await LockAndCheckAnkaAsync(message, "安價截止後不能編輯。", cancellationToken);
        if (ankaError != null)
        {
            return ankaError;
        }

        message.Content = sanitizedContent;
        message.UpdateTime = DateTime.Now;

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var result = new
        {
            message.MessageID,
            message.ProfileID,
            message.Content,
            message.UpdateTime,
            UpdateTimeRelative = TimePeriodHelper.Get(message.UpdateTime),
            Profile = new
            {
                message.Profile.UserName,
                ImageUrl = ImagePlaceholder.AvatarOrDefault(message.Profile.ImageUrl, message.ProfileID)
            },
            AgreesCount = await CountAgreesAsync(id),
            IsAgreedByCurrentUser = await context.Agrees.AnyAsync(a => a.MessageID == id && a.ProfileID == userId, CancellationToken.None),
            CanUpdate = true, // If we got here, it's true
            CanDelete = (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete)).Succeeded,
            CanBlock = (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Block)).Succeeded,
            IsBlocked = message.Block,
            message.IsAnka,
            message.IsAnkaAdopted,
            message.AnkaReviewNote,
            message.IsAnkaDrawn,
            AnkaNumber = (int?)null
        };

        return result;
    }

    /// <summary>
    /// 封鎖或解除封鎖回覆。安價截止後不能刪除，違規內容用封鎖處理（Issue #403）
    /// </summary>
    /// <param name="id">回覆 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPost("{id}/block")]
    [Authorize]
    public async Task<IActionResult> ToggleBlockAsync(int id, CancellationToken cancellationToken)
    {
        var message = await context.Messages.FindAsync([id], cancellationToken);
        if (message == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        message.Block = !message.Block;
        await context.SaveChangesAsync(cancellationToken);

        return Ok(new { isBlocked = message.Block });
    }
}
