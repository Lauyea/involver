using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models;

using Involver.Authorization.Message;
using Involver.Common;
using Involver.Extensions; // Add this using for .ToMd5()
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
    IAnkaService ankaService) : ControllerBase
{
    /// <summary>
    /// 取得回覆列表的路由名稱，新增回覆後的 Location 標頭用
    /// </summary>
    private const string GetMessagesRouteName = "GetMessages";

    /// <summary>
    /// 取得評論底下的所有回覆；回覆者是作品所屬系列的核心讀者時附上標記文字
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpGet("ByComment/{commentId}", Name = GetMessagesRouteName)]
    [AllowAnonymous]
    public async Task<ActionResult<IEnumerable<object>>> GetMessagesAsync(int commentId, CancellationToken cancellationToken)
    {
        var messages = await context.Messages
            .Include(m => m.Profile)
            .Include(m => m.Agrees)
            .Where(m => m.CommentID == commentId)
            .OrderBy(m => m.MessageID)
            .ToListAsync(); // Not AsNoTracking because we need to pass entities to authorization service

        var userIds = messages.Select(m => m.ProfileID).Distinct().ToList();
        var users = await context.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u);
        var currentUserId = userManager.GetUserId(User);

        // 和評論一樣，標示作品所屬系列的核心讀者（Issue #340）
        var seriesId = await coreReaderService.GetSeriesIdOfCommentAsync(commentId, cancellationToken);
        var coreReaderLabel = seriesId == null ? null : await coreReaderService.GetLabelAsync(seriesId.Value, cancellationToken);
        var coreReaderIds = coreReaderLabel == null
            ? []
            : await coreReaderService.FilterCoreReadersAsync(seriesId!.Value, userIds, cancellationToken);

        // 安價截止後不能編輯或刪除；抽選後替採用的安價編號（Issue #403）
        var ankaDeadline = await context.Comments
            .Where(c => c.CommentID == commentId)
            .Select(c => c.AnkaDeadline)
            .FirstOrDefaultAsync(cancellationToken);
        var isAnkaClosed = ankaDeadline != null && ankaDeadline <= ankaService.Now;
        var ankaNumbers = AnkaService.NumberAdopted(messages.Where(m => m.IsAnka));

        var result = new List<object>();

        foreach (var message in messages)
        {
            var isLocked = message.IsAnka && isAnkaClosed;
            var canUpdate = !isLocked && (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Update)).Succeeded;
            var canDelete = !isLocked && (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete)).Succeeded;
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
                    message.Profile.UserName,
                    message.Profile.ImageUrl,
                    EmailMd5 = users.TryGetValue(message.ProfileID, out InvolverUser value) ? value.Email.ToMd5() : string.Empty
                },
                CoreReaderLabel = coreReaderIds.Contains(message.ProfileID) ? coreReaderLabel : null,
                Agrees = message.Agrees.Select(a => new { a.AgreeID, a.ProfileID }).ToList(),
                IsAgreedByCurrentUser = currentUserId != null && message.Agrees.Any(a => a.ProfileID == currentUserId),
                CanUpdate = canUpdate,
                CanDelete = canDelete,
                CanBlock = canBlock,
                IsBlocked = message.Block,
                message.IsAnka,
                message.IsAnkaAdopted,
                message.AnkaRejectReason,
                message.IsAnkaDrawn,
                AnkaNumber = ankaNumbers.TryGetValue(message.MessageID, out var number) ? number : (int?)null
            });
        }

        return result;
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
        public string Content { get; set; }

        /// <summary>
        /// 讀者把這則回覆標記為安價（Issue #403）
        /// </summary>
        public bool IsAnka { get; set; }
    }

    // POST: api/MessagesApi
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<object>> CreateMessage(MessageCreateDto messageDto)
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
        if (await context.IsBannedAsync(user.Id))
        {
            return Forbid();
        }

        // 安價：還在開放期間、不是作者、每人一則（Issue #403）
        if (messageDto.IsAnka)
        {
            var check = await ankaService.CanSubmitAsync(messageDto.CommentId, user.Id);
            if (!check.Succeeded)
            {
                return check.ToActionResult(this);
            }
        }

        var message = new Message
        {
            ProfileID = userManager.GetUserId(User),
            CommentID = messageDto.CommentId,
            Content = CustomHtmlSanitizer.SanitizeHtml(messageDto.Content),
            UpdateTime = DateTime.Now,
            IsAnka = messageDto.IsAnka
        };

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        context.Messages.Add(message);
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException) when (message.IsAnka)
        {
            // 連點送出時，唯一索引擋下同一位讀者的第二則安價
            return Conflict(new { error = "你已經提過安價了，每人一則。" });
        }

        // 通知評論者與之前留言過的人；網址由 NotificationSetter 依評論所在的頁面組出
        await notificationSetter.ForReplyAsync(message);

        // Reload the message to include related entities for the response
        var createdMessage = await context.Messages
            .Include(m => m.Profile)
            .Include(m => m.Agrees)
            .FirstOrDefaultAsync(m => m.MessageID == message.MessageID);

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
                createdMessage.Profile.ImageUrl,
                EmailMd5 = user.Email.ToMd5()
            },
            CoreReaderLabel = await GetCoreReaderLabelAsync(createdMessage.CommentID, createdMessage.ProfileID, CancellationToken.None),
            Agrees = createdMessage.Agrees.Select(a => new { a.AgreeID, a.ProfileID }).ToList(),
            IsAgreedByCurrentUser = false, // A newly created message won't be agreed by the creator yet
            CanUpdate = true, // Creator can always update
            CanDelete = true, // Creator can always delete
            CanBlock = (await authorizationService.AuthorizeAsync(User, createdMessage, MessageOperations.Block)).Succeeded,
            IsBlocked = false,
            createdMessage.IsAnka,
            createdMessage.IsAnkaAdopted,
            createdMessage.AnkaRejectReason,
            createdMessage.IsAnkaDrawn,
            AnkaNumber = (int?)null
        };

        return CreatedAtRoute(GetMessagesRouteName, new { commentId = createdMessage.CommentID }, result);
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
        await CheckMissionsAsync(message, userId, cancellationToken);
        // The second SaveChanges is inside CheckMissionsAsync

        // Check achievements for user
        List<Toast> userToasts = await achievementService.EvaluateAsync(userId, [AchievementMetric.AgreesGiven], cancellationToken);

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
    /// 贊同回覆後完成任務、檢查成就並通知回覆者
    /// </summary>
    /// <param name="message">被贊同的回覆</param>
    /// <param name="agreerId">贊同者的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task CheckMissionsAsync(Message message, string agreerId, CancellationToken cancellationToken)
    {
        string authorId = message.ProfileID;
        // Do not check missions if the user agrees their own message
        if (authorId == agreerId)
        {
            return;
        }

        Profile authorProfile = await context.Profiles
            .Where(p => p.ProfileID == authorId)
            .FirstOrDefaultAsync(cancellationToken);

        if (authorProfile == null) return;

        // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
        // 按讚已經存檔，任務與通知不因使用者離開頁面而中斷
        await missionService.CompleteAsync(authorProfile.ProfileID, MissionType.BeAgreed, CancellationToken.None);

        var toasts = await achievementService.EvaluateAsync(authorProfile.ProfileID, AchievementTriggers.AgreeReceived, cancellationToken);

        // 通知留言者
        await notificationSetter.ForReplyAgreedAsync(message, agreerId, toasts, CancellationToken.None);

        await context.SaveChangesAsync(cancellationToken);
    }

    // DELETE: api/MessagesApi/5
    [HttpDelete("{id}")]
    [Authorize]
    public async Task<IActionResult> DeleteMessage(int id)
    {
        var message = await context.Messages.FindAsync(id);
        if (message == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 安價截止後不能刪除（管理員也一樣），違規內容改用封鎖（Issue #403）
        if (await ankaService.IsMessageLockedAsync(message))
        {
            return BadRequest(new { error = "安價截止後不能刪除，違規內容請用封鎖。" });
        }

        // Agrees 對回覆的 FK 是 NO ACTION，要先刪掉按讚，否則有人按過讚的回覆會刪除失敗
        await using var transaction = await context.Database.BeginTransactionAsync();

        await context.Agrees
            .Where(a => a.MessageID == id)
            .ExecuteDeleteAsync();

        context.Messages.Remove(message);
        await context.SaveChangesAsync();
        await transaction.CommitAsync();

        return NoContent();
    }

    public class MessageUpdateDto
    {
        public string Content { get; set; }
    }

    // PUT: api/MessagesApi/5
    [HttpPut("{id}")]
    [Authorize]
    public async Task<ActionResult<object>> UpdateMessage(int id, MessageUpdateDto messageUpdateDto)
    {
        var message = await context.Messages
            .Include(m => m.Profile)
            .Include(m => m.Agrees)
            .FirstOrDefaultAsync(m => m.MessageID == id);

        if (message == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, message, MessageOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 安價截止後不能編輯（Issue #403）
        if (await ankaService.IsMessageLockedAsync(message))
        {
            return BadRequest(new { error = "安價截止後不能編輯。" });
        }

        if (string.IsNullOrEmpty(messageUpdateDto.Content))
        {
            return BadRequest("Content cannot be empty.");
        }

        message.Content = CustomHtmlSanitizer.SanitizeHtml(messageUpdateDto.Content);
        message.UpdateTime = DateTime.Now;

        await context.SaveChangesAsync();

        // Refetch the user to get the email for the MD5 hash
        var user = await userManager.FindByIdAsync(message.ProfileID);
        if (user == null) { return NotFound(); } // Should not happen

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
                message.Profile.ImageUrl,
                EmailMd5 = user.Email.ToMd5()
            },
            Agrees = message.Agrees.Select(a => new { a.AgreeID, a.ProfileID }).ToList(),
            IsAgreedByCurrentUser = userManager.GetUserId(User) != null && message.Agrees.Any(a => a.ProfileID == userManager.GetUserId(User)),
            CanUpdate = true, // If we got here, it's true
            CanDelete = (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Delete)).Succeeded,
            CanBlock = (await authorizationService.AuthorizeAsync(User, message, MessageOperations.Block)).Succeeded,
            IsBlocked = message.Block,
            message.IsAnka,
            message.IsAnkaAdopted,
            message.AnkaRejectReason,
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
