using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Authorization.Comment;
using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Api;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Controllers;

[Route("api/v1/comments")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class CommentsApiController(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    IAuthorizationService authorizationService,
    INotificationSetter notificationSetter,
    IAchievementService achievementService,
    IMissionService missionService,
    ICoreReaderService coreReaderService,
    IAnkaService ankaService,
    IVotingSummaryService votingSummaryService,
    ILogger<CommentsApiController> logger) : ControllerBase
{
    /// <summary>
    /// 新增與編輯評論的請求大小上限。UTF-8 一個字元最多 3 個位元組，再加上其他欄位；
    /// 多留一些空間，只超過一點的內容才會收到長度的說明
    /// </summary>
    private const long MaxRequestBytes = (Parameters.CommentHtmlLength * 3) + 64_000;

    /// <summary>
    /// 取得一頁評論
    /// </summary>
    /// <param name="from">評論所在的功能：Articles、Novels、Episodes</param>
    /// <param name="fromID">功能的 ID</param>
    /// <param name="page">頁碼</param>
    /// <param name="sortBy">排序：oldest、newest、most_agrees</param>
    /// <param name="ownerId">作者 ID（搭配 authorOnly）</param>
    /// <param name="authorOnly">只看作者的評論</param>
    /// <param name="focusId">要定位的評論 ID；有值時忽略 page，改回傳這則評論所在的頁（most_agrees 排序不支援）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁評論；作品不存在，或目前的使用者看不到時 404</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetCommentsAsync([FromQuery] string from, [FromQuery] int fromID, [FromQuery] int page = 1, [FromQuery] string sortBy = "oldest", [FromQuery] string ownerId = null, [FromQuery] bool authorOnly = false, [FromQuery] int? focusId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<Comment> commentsQuery = context.Comments
            .Include(c => c.Profile)
            .Include(c => c.Dices);

        bool isCommentOrderFixed;

        // 作品不公開（已刪除或被封鎖）時，或別人還沒發布的章節，看得到評論也不能互動
        bool isReadOnly;

        // 能互動但只有成員能發言的作品（Issue #396）：可以贊同，不能回覆或編輯
        bool canReply;

        // 留言所屬小說，用來查留言作者對這部小說的 Involve 資訊（文章留言不顯示）
        int? involvingNovelId = null;

        // 作品所屬的系列，用來標示系列的核心讀者（Issue #340）
        int? seriesId = null;

        var currentUserID = userManager.GetUserId(User);
        var viewer = User.ToContentViewer(currentUserID);
        var nowUtc = DateTime.UtcNow;

        // 只取需要的欄位，不載入文章或章節全文。沒有帶 from 時是 null，和不認得的值一樣回 400
        switch (from?.ToLower())
        {
            case "articles":
                var article = await context.Articles
                    .WhereReadable(viewer)
                    .Where(a => a.ArticleID == fromID)
                    .Select(a => new { a.IsCommentOrderFixed, a.SeriesId, IsHidden = a.IsDeleted || a.Block })
                    .FirstOrDefaultAsync(cancellationToken);
                if (article == null)
                {
                    return NotFound();
                }
                isCommentOrderFixed = article.IsCommentOrderFixed;
                isReadOnly = article.IsHidden;
                canReply = !isReadOnly;
                seriesId = article.SeriesId;
                commentsQuery = commentsQuery.Where(c => c.ArticleID == fromID);
                break;
            case "novels":
                var novel = await context.Novels
                    .WhereReadable(viewer)
                    .Where(n => n.NovelID == fromID)
                    .Select(n => new { n.IsCommentOrderFixed, n.SeriesId })
                    .FirstOrDefaultAsync(cancellationToken);
                if (novel == null)
                {
                    return NotFound();
                }
                isCommentOrderFixed = novel.IsCommentOrderFixed;
                isReadOnly = !await context.Novels
                    .WhereInteractable(currentUserID)
                    .AnyAsync(n => n.NovelID == fromID, cancellationToken);
                canReply = !isReadOnly && await context.Novels
                    .WhereCommentable(currentUserID)
                    .AnyAsync(n => n.NovelID == fromID, cancellationToken);
                seriesId = novel.SeriesId;
                involvingNovelId = fromID;
                commentsQuery = commentsQuery.Where(c => c.NovelID == fromID);
                break;
            case "episodes":
                var episode = await context.Episodes
                    .WhereReadable(viewer, nowUtc)
                    .Where(e => e.EpisodeID == fromID)
                    .Select(e => new { e.IsCommentOrderFixed, e.NovelID, e.Novel!.SeriesId })
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if (episode == null)
                {
                    return NotFound();
                }
                isCommentOrderFixed = episode.IsCommentOrderFixed;
                isReadOnly = !await context.Episodes
                    .WhereInteractable(currentUserID, nowUtc)
                    .AnyAsync(e => e.EpisodeID == fromID, cancellationToken);
                canReply = !isReadOnly && await context.Episodes
                    .WhereCommentable(currentUserID, nowUtc)
                    .AnyAsync(e => e.EpisodeID == fromID, cancellationToken);
                involvingNovelId = episode.NovelID;
                seriesId = episode.SeriesId;
                commentsQuery = commentsQuery.Where(c => c.EpisodeID == fromID);
                break;
            default:
                return BadRequest("Invalid 'from' parameter.");
        }

        if (authorOnly && !string.IsNullOrEmpty(ownerId))
        {
            commentsQuery = commentsQuery.Where(c => c.ProfileID == ownerId);
        }

        if (isCommentOrderFixed)
        {
            sortBy = "oldest";
        }

        // 從通知或分享連結（#comment-123）進來時，直接載入那則評論所在的頁
        if (focusId is int targetId && await commentsQuery.AnyAsync(c => c.CommentID == targetId, cancellationToken))
        {
            int? before = sortBy?.ToLower() switch
            {
                "newest" => await commentsQuery.CountAsync(c => c.CommentID > targetId, cancellationToken),
                "most_agrees" => null,
                _ => await commentsQuery.CountAsync(c => c.CommentID < targetId, cancellationToken),
            };

            if (before is int count)
            {
                page = count / Parameters.CommetPageSize + 1;
            }
        }

        commentsQuery = sortBy?.ToLower() switch
        {
            "newest" => commentsQuery.OrderByDescending(c => c.CommentID),
            "most_agrees" => commentsQuery.OrderByDescending(c => c.Agrees.Count).ThenBy(c => c.CommentID),
            _ => commentsQuery.OrderBy(c => c.CommentID),
        };
        var paginatedComments = await PaginatedList<Comment>.CreateAsync(commentsQuery.AsNoTracking(), page, Parameters.CommetPageSize, cancellationToken);

        var commentIds = paginatedComments.Select(c => c.CommentID).ToList();
        var profileIds = paginatedComments.Select(c => c.ProfileID).Distinct().ToList();

        var messageCounts = await context.Messages
            .Where(m => commentIds.Contains(m.CommentID))
            .GroupBy(m => m.CommentID)
            .Select(g => new { CommentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CommentId, x => x.Count, cancellationToken);

        // 按讚數在資料庫端計算，不載入整個 Agrees 集合
        var agreeCounts = await context.Agrees
            .Where(a => a.CommentID != null && commentIds.Contains(a.CommentID.Value))
            .GroupBy(a => a.CommentID.Value)
            .Select(g => new { CommentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CommentId, x => x.Count, cancellationToken);

        var agreedCommentIds = new HashSet<int>();

        if (currentUserID != null)
        {
            var agreedIds = await context.Agrees
                .Where(a => a.ProfileID == currentUserID
                    && a.CommentID != null
                    && commentIds.Contains(a.CommentID.Value))
                .Select(a => a.CommentID.Value)
                .ToListAsync(cancellationToken);

            agreedCommentIds = [.. agreedIds];
        }

        // 只查這一頁留言作者對這部小說的 Involve 紀錄，不載入整部小說的所有 Involver
        var involverInfos = new Dictionary<string, Involving>();

        if (involvingNovelId != null)
        {
            var involvings = await context.Involvings
                .Where(i => i.NovelID == involvingNovelId && profileIds.Contains(i.InvolverID))
                .OrderBy(i => i.InvolvingID)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            foreach (var involving in involvings)
            {
                involverInfos.TryAdd(involving.InvolverID, involving);
            }
        }

        var coreReaderLabel = await GetCoreReaderLabelAsync(seriesId, cancellationToken);
        var coreReaderIds = coreReaderLabel == null
            ? []
            : await coreReaderService.FilterCoreReadersAsync(seriesId!.Value, profileIds, cancellationToken);

        // 開放安價的狀態（Issue #403）
        var ankaSummaries = await ankaService.GetSummariesAsync(paginatedComments, currentUserID, cancellationToken);

        // 放在評論裡的投票（Issue #426）
        var votingSummaries = await votingSummaryService.GetByCommentsAsync(commentIds, currentUserID, cancellationToken);

        // 有投票的評論不能刪除；評論被封鎖時不回傳摘要，所以要另外查
        var votingCommentIds = (await context.Votings
            .Where(v => v.CommentID != null && commentIds.Contains(v.CommentID.Value))
            .Select(v => v.CommentID.Value)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var commentDtos = new List<CommentDto>();

        foreach (var comment in paginatedComments)
        {
            // 被封鎖的評論不能編輯，本人也不能刪除，否則處理違規時沒有內容可以看
            var canEdit = canReply && !comment.Block
                && (await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Update)).Succeeded;
            ankaSummaries.TryGetValue(comment.CommentID, out var anka);
            // 安價截止後，底下有安價的留言不能刪除，否則安價會一起被刪掉（Issue #403）
            var isAnkaLocked = anka is { IsOpen: false, Count: > 0 };
            var hasVoting = votingCommentIds.Contains(comment.CommentID);
            var canDelete = !isAnkaLocked && !hasVoting && CanDeleteBlocked(comment) && (await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Delete)).Succeeded;
            var canBlock = (await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Block)).Succeeded;

            string involverInfoString = null;

            if (involverInfos.TryGetValue(comment.ProfileID, out var involverInfo))
            {
                involverInfoString = $"月 Involve: {involverInfo.MonthlyValue:0.##} In幣 | 總 Involve: {involverInfo.TotalValue:0.##} In幣";
            }

            commentDtos.Add(new CommentDto
            {
                CommentID = comment.CommentID,
                Content = SanitizeCommentContent(comment.Content.Replace("\r\n", "<br />"), comment.DiceRolledCount),
                UpdateTime = TimePeriodHelper.Get(comment.UpdateTime),
                FullUpdateTime = comment.UpdateTime.ToString("yyyy/MM/dd HH:mm:ss"),
                ProfileID = comment.ProfileID,
                UserName = comment.Profile.UserName,
                UserImageUrl = ImagePlaceholder.AvatarOrDefault(comment.Profile.ImageUrl, comment.ProfileID),
                InvolverInfo = involverInfoString,
                CoreReaderLabel = coreReaderIds.Contains(comment.ProfileID) ? coreReaderLabel : null,
                Dices = ToDiceDtos(comment.Dices),
                HasRolledDice = comment.DiceRolledCount > 0,
                MessagesCount = messageCounts.TryGetValue(comment.CommentID, out var count) ? count : 0,
                AgreesCount = agreeCounts.TryGetValue(comment.CommentID, out var agreeCount) ? agreeCount : 0,
                IsAgreedByCurrentUser = agreedCommentIds.Contains(comment.CommentID),
                CanEdit = canEdit,
                CanDelete = canDelete,
                CanBlock = canBlock,
                CanInteract = !isReadOnly,
                CanReply = canReply,
                IsBlocked = comment.Block,
                Anka = anka,
                Voting = votingSummaries.GetValueOrDefault(comment.CommentID)
            });
        }

        var paginationMetadata = new
        {
            paginatedComments.TotalPages,
            paginatedComments.PageIndex,
            paginatedComments.HasPreviousPage,
            paginatedComments.HasNextPage
        };

        Response.Headers.Append("X-Pagination", System.Text.Json.JsonSerializer.Serialize(paginationMetadata));

        return Ok(commentDtos);
    }

    /// <summary>
    /// 新增評論
    /// </summary>
    /// <param name="createDto">評論內容、所在的頁面、擲骰與開放安價的設定</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新增的評論、評論的總頁數與解鎖的成就；內容太長時 400，作品不存在或不公開時 404</returns>
    [MemberWriteGroup(MemberWriteGroup.Publish)]
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> CreateCommentAsync([FromBody] CreateCommentDto createDto, CancellationToken cancellationToken)
    {
        var user = await userManager.GetUserAsync(User);

        if (user == null)
        {
            return Unauthorized();
        }

        var comment = new Comment
        {
            // 簡單輸入框送出的是純文字，先轉成 HTML 段落（跳脫特殊字元、換行轉 <br>），之後和編輯器的內容走同一套消毒與擲骰
            Content = createDto.IsPlainText ? createDto.Content.PlainTextToHtml(alwaysEncode: true) : createDto.Content,
            ProfileID = user.Id,
            UpdateTime = System.DateTime.Now
        };

        var isAuthorized = await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 只能評論公開的作品，限制只有成員能發言的只有成員可以（Issue #396）；排定中、尚未發布的章節只有作者能評論（Issue #270）
        bool canComment;
        switch (createDto.From?.ToLower())
        {
            case "articles":
                comment.ArticleID = createDto.FromID;
                canComment = await context.Articles
                    .WhereInteractable()
                    .AnyAsync(a => a.ArticleID == createDto.FromID, cancellationToken);
                break;
            case "novels":
                comment.NovelID = createDto.FromID;
                canComment = await context.Novels
                    .WhereCommentable(user.Id)
                    .AnyAsync(n => n.NovelID == createDto.FromID, cancellationToken);
                break;
            case "episodes":
                comment.EpisodeID = createDto.FromID;
                canComment = await context.Episodes
                    .WhereCommentable(user.Id, DateTime.UtcNow)
                    .AnyAsync(e => e.EpisodeID == createDto.FromID, cancellationToken);
                break;
            default:
                return BadRequest("Invalid 'from' parameter.");
        }

        if (!canComment)
        {
            return NotFound(new { error = "找不到這個作品，或目前不能評論。" });
        }

        // 開放安價（Issue #403）：只有作品作者能在章節留言開放，截止時間要晚於現在
        if (createDto.AnkaDeadline is DateTime ankaDeadline)
        {
            if (comment.EpisodeID is not int ankaEpisodeId)
            {
                return BadRequest(new { error = "只有章節的留言可以開放安價。" });
            }
            if (!await ankaService.IsEpisodeAuthorAsync(ankaEpisodeId, user.Id, cancellationToken))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "只有作者能開放安價。" });
            }
            if (ankaDeadline <= ankaService.Now)
            {
                return BadRequest(new { error = "安價的截止時間要晚於現在。" });
            }
            comment.AnkaDeadline = ankaDeadline;
        }

        // 先消毒再移除使用者自己寫的系統骰標記（Issue #301）：消毒會還原屬性裡的字元參照，
        // 避免 class="dice&#45;roll-info" 這類寫法躲過檢查；之後才擲骰並附上網站自己的標記
        var sanitizedContent = CustomHtmlSanitizer.SanitizeHtml(comment.Content);
        // 消毒會改寫標籤與樣式，長度和送出的不同，存檔前再檢查一次
        if (sanitizedContent?.Length > Parameters.CommentHtmlLength)
        {
            return BadRequest(new { error = CreateCommentDto.ContentTooLongMessage });
        }
        comment.Content = DiceHelper.RemoveSystemDiceMarkers(sanitizedContent);

        // Dice roll logic
        comment.Dices = [];

        // Handle UI-based dice rolls（介面擲骰只在章節留言區提供，from 是 "episodes"）
        if (createDto.RollTimes > 0 && createDto.DiceSides > 0 && createDto.From.Equals("episodes", StringComparison.OrdinalIgnoreCase))
        {
            Random random = new();
            for (int i = 0; i < createDto.RollTimes; i++)
            {
                comment.Dices.Add(new Dice
                {
                    Sides = createDto.DiceSides,
                    Value = random.Next(1, createDto.DiceSides + 1)
                });
            }

            // Replace DiceTotal placeholder
            int diceTotal = comment.Dices.Sum(d => d.Value);
            string diceTotalString = $"UI's DiceTotal: {diceTotal}";
            comment.Content = comment.Content.Replace("DiceTotal", diceTotalString);
        }

        // Handle text-based dice rolls
        string contentWithDiceRolls = comment.Content;
        DiceHelper.ReplaceRollDiceString(ref contentWithDiceRolls, out int textDiceRolled);
        comment.Content = contentWithDiceRolls;

        // 指令骰與介面擲骰合計擲出的骰子顆數：留言上的這個欄位決定留言能不能編輯、顯示時保不保留系統骰標記
        int totalDiceRolled = textDiceRolled + comment.Dices.Count;
        comment.DiceRolledCount = totalDiceRolled;
        bool hasDices = totalDiceRolled > 0;

        // 系統擲骰標記：指令骰與介面擲骰合計擲出的骰子顆數（Issue #301）
        if (hasDices)
        {
            comment.Content += $"<p class='dice-roll-info' data-dicecount='{totalDiceRolled}'>🎲 此評論擲了 {totalDiceRolled} 顆骰子</p>";
        }

        context.Comments.Add(comment);

        await context.SaveChangesAsync(cancellationToken);

        // Mission check：任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
        // TODO: Add a way to notify user of mission completion
        // 評論已經存檔，任務、通知與成就不因使用者離開頁面而中斷，失敗也只記錄。私人房間裡的評論不算任務（Issue #396）
        await context.TryFollowUpAsync(logger, "LeaveComment mission", comment.CommentID, async token =>
        {
            if (await IsMissionEligibleAsync(comment.CommentID, token))
            {
                await missionService.CompleteAsync(user.Id, MissionType.LeaveComment, token);
            }
        }, CancellationToken.None);

        // 通知作品作者；網址由 NotificationSetter 依評論所在的頁面組出
        await context.TryFollowUpAsync(logger, "Comment notification", comment.CommentID,
            token => notificationSetter.ForCommentAsync(comment, token), CancellationToken.None);

        // 作者開了新的安價：馬上通知讀者，不等排程，否則即時場可能已經截止（Issue #425）
        if (comment.AnkaDeadline != null)
        {
            await context.TryFollowUpAsync(logger, "Anka notification", comment.CommentID,
                token => notificationSetter.ForAnkaOpenedAsync(comment.CommentID, token), CancellationToken.None);
        }

        // Achievement check and get achievement toasts
        List<Toast> toasts = [];
        await context.TryFollowUpAsync(logger, "Comment achievements", comment.CommentID, async token => toasts = await achievementService.EvaluateAsync(
            user.Id,
            hasDices ? [.. AchievementTriggers.CommentPosted, .. AchievementTriggers.DiceRolled] : AchievementTriggers.CommentPosted, token), CancellationToken.None);

        // Calculate the new total pages
        IQueryable<Comment> commentsQuery = context.Comments;
        switch (createDto.From.ToLower())
        {
            case "articles":
                commentsQuery = commentsQuery.Where(c => c.ArticleID == createDto.FromID);
                break;
            case "novels":
                commentsQuery = commentsQuery.Where(c => c.NovelID == createDto.FromID);
                break;
            case "episodes":
                commentsQuery = commentsQuery.Where(c => c.EpisodeID == createDto.FromID);
                break;
        }
        var totalComments = await commentsQuery.CountAsync(cancellationToken);
        var newTotalPages = (int)Math.Ceiling(totalComments / (double)Parameters.CommetPageSize);

        // Map to DTO to return
        var commenterProfile = await context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == user.Id, cancellationToken);
        var newCommentDto = new CommentDto
        {
            CommentID = comment.CommentID,
            Content = CustomHtmlSanitizer.SanitizeHtml(comment.Content.Replace("\n", "<br />")),
            UpdateTime = TimePeriodHelper.Get(comment.UpdateTime),
            FullUpdateTime = comment.UpdateTime.ToString("yyyy/MM/dd HH:mm:ss"),
            ProfileID = comment.ProfileID,
            UserName = commenterProfile.UserName,
            UserImageUrl = ImagePlaceholder.AvatarOrDefault(commenterProfile.ImageUrl, comment.ProfileID),
            InvolverInfo = null, // To be implemented
            CoreReaderLabel = await GetNewCommentCoreReaderLabelAsync(comment, cancellationToken),
            Dices = ToDiceDtos(comment.Dices),
            HasRolledDice = hasDices,
            MessagesCount = 0, // New comment has no messages
            AgreesCount = 0,
            IsAgreedByCurrentUser = false,
            CanEdit = true, // User can always edit their own new comment
            CanDelete = true, // User can always delete their own new comment
            CanBlock = (await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Block)).Succeeded,
            CanInteract = true,
            CanReply = true,
            IsBlocked = comment.Block,
            Anka = (await ankaService.GetSummariesAsync([comment], user.Id, cancellationToken)).GetValueOrDefault(comment.CommentID)
        };

        var response = new
        {
            Comment = newCommentDto,
            NewTotalPages = newTotalPages,
            Toasts = toasts
        };

        return CreatedAtAction(nameof(GetCommentsAsync), new { from = createDto.From, fromID = createDto.FromID }, response);
    }

    /// <summary>
    /// 編輯留言
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="updateDto">新的留言內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>解鎖的成就（目前是空的）；有擲骰或內容太長時 400</returns>
    [HttpPut("{id}")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> UpdateCommentAsync(int id, [FromBody] UpdateCommentDto updateDto, CancellationToken cancellationToken)
    {
        var comment = await context.Comments.FindAsync([id], cancellationToken);

        if (comment == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Update);
        if (!isAuthorized.Succeeded || comment.Block)
        {
            return Forbid();
        }

        var canComment = await context.Comments
            .WhereCommentable(userManager.GetUserId(User), DateTime.UtcNow)
            .AnyAsync(c => c.CommentID == id, cancellationToken);
        if (!canComment)
        {
            // 檢查權限的同時被封鎖、所在的作品不公開，或已經不是成員
            return await context.Comments.AnyAsync(c => c.CommentID == id && c.Block, cancellationToken) ? Forbid() : NotFound();
        }

        // 有擲骰的留言不能編輯（畫面上也不顯示編輯），伺服器同樣擋下，系統骰的結果與標記才不會被改掉（Issue #301）
        if (comment.DiceRolledCount > 0)
        {
            return BadRequest("有擲骰的留言不能編輯。");
        }

        // 和建立留言一樣，先消毒、檢查長度，再移除使用者寫的系統骰標記，防止靠編輯偽造擲骰標記
        var sanitizedContent = CustomHtmlSanitizer.SanitizeHtml(updateDto.Content);
        if (sanitizedContent?.Length > Parameters.CommentHtmlLength)
        {
            return BadRequest(new { error = CreateCommentDto.ContentTooLongMessage });
        }
        var newContent = DiceHelper.RemoveSystemDiceMarkers(sanitizedContent);
        var updateTime = System.DateTime.Now;

        // 只更新內容與時間，評論的其他欄位維持資料庫目前的值；存檔時再確認一次沒有被封鎖
        int updated = await context.Comments
            .Where(c => c.CommentID == id && !c.Block)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Content, newContent)
                .SetProperty(c => c.UpdateTime, updateTime), cancellationToken);

        if (updated == 0)
        {
            bool exists = await context.Comments.AnyAsync(c => c.CommentID == id, cancellationToken);
            return exists ? Forbid() : NotFound();
        }

        return Ok(new { Toasts = Array.Empty<Toast>() });
    }

    /// <summary>
    /// 刪除留言，連同底下的回覆與按讚。有投票的評論不能刪除（Issue #426）；被封鎖的只有管理員能刪除
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [AllowBannedMember("刪除自己的內容")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteCommentAsync(int id, CancellationToken cancellationToken)
    {
        var comment = await context.Comments.FindAsync([id], cancellationToken);
        if (comment == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Delete);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        if (!CanDeleteBlocked(comment))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "這則評論已被封鎖，不能刪除。" });
        }

        // Agrees 對留言與回覆的 FK 是 NO ACTION（避免與 Profile 形成多重串聯刪除路徑），
        // 要先刪掉這則留言及其回覆的按讚，否則有人按過讚的留言會刪除失敗
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 安價的截止與抽選、新增投票都會先鎖同一則評論，鎖住之後才檢查能不能刪除
        if (!await context.LockCommentAsync(id, cancellationToken))
        {
            return NotFound();
        }

        await context.Entry(comment).ReloadAsync(cancellationToken);

        // 安價截止後，底下有安價的留言不能刪除（管理員也一樣），違規內容改用封鎖（Issue #403）
        if (await ankaService.IsCommentLockedAsync(comment, cancellationToken))
        {
            return BadRequest(new { error = "安價截止後不能刪除這則留言，違規內容請用封鎖。" });
        }

        // 有投票的評論不能刪除（管理員也一樣）：讀者可能花了 In 幣，違規內容改用封鎖（Issue #426）
        if (await context.Votings.AnyAsync(v => v.CommentID == id, cancellationToken))
        {
            return BadRequest(new { error = "有投票的評論不能刪除，違規內容請用封鎖。" });
        }

        await context.Agrees
            .Where(a => a.CommentID == id || a.Message.CommentID == id)
            .ExecuteDeleteAsync(cancellationToken);

        context.Comments.Remove(comment);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// 贊同或取消贊同留言，第一次贊同時替留言者與贊同者檢查成就
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPost("{id}/agree")]
    public async Task<IActionResult> ToggleAgreeAsync(int id, CancellationToken cancellationToken)
    {
        var currentUserID = userManager.GetUserId(User);
        if (currentUserID == null)
        {
            return Unauthorized();
        }

        var comment = await context.Comments
            .FirstOrDefaultAsync(c => c.CommentID == id, cancellationToken);

        if (comment == null)
        {
            return NotFound();
        }

        // 只查自己那一筆，不載入這則留言的全部 Agree
        var existingAgree = await context.Agrees
            .FirstOrDefaultAsync(a => a.CommentID == id && a.ProfileID == currentUserID, cancellationToken);

        if (existingAgree != null)
        {
            // Un-agree
            context.Agrees.Remove(existingAgree);
            await context.SaveChangesAsync(cancellationToken);

            return Ok(new { agreesCount = await CountAgreesAsync(id), Toasts = new List<Toast>() });
        }

        // 收回不受限制；新的贊同只能給公開作品裡沒有被封鎖的評論
        if (!await CanInteractAsync(id, cancellationToken))
        {
            return NotFound();
        }

        // Agree
        var agree = new Agree
        {
            CommentID = id,
            ProfileID = currentUserID,
            UpdateTime = System.DateTime.Now
        };
        context.Agrees.Add(agree);

        try
        {
            await context.SaveChangesAsync(cancellationToken); // Save agree first
        }
        catch (DbUpdateException)
        {
            // 連點時另一個請求已經先按讚，Unique 索引擋下重複的那筆，結果仍是「已按讚」
            context.Entry(agree).State = EntityState.Detached;
            return Ok(new { agreesCount = await CountAgreesAsync(id), Toasts = new List<Toast>() });
        }

        // Check mission and achievements for the comment owner
        // 按讚已經存檔，任務、成就與通知不因使用者離開頁面而中斷，失敗也只記錄：回報失敗的話，再按一次會變成收回
        if (comment.ProfileID != currentUserID
            && await context.Profiles.AnyAsync(p => p.ProfileID == comment.ProfileID, CancellationToken.None))
        {
            // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            await context.TryFollowUpAsync(logger, "BeAgreed mission", comment.CommentID, async token =>
            {
                if (await IsMissionEligibleAsync(comment.CommentID, token))
                {
                    await missionService.CompleteAsync(comment.ProfileID, MissionType.BeAgreed, token);
                }
            }, CancellationToken.None);

            List<Toast> toasts = [];
            await context.TryFollowUpAsync(logger, "Agree received achievements", comment.CommentID,
                async token => toasts = await achievementService.EvaluateAsync(comment.ProfileID, AchievementTriggers.AgreeReceived, token), CancellationToken.None);

            // 通知評論者
            await context.TryFollowUpAsync(logger, "Agree notification", comment.CommentID,
                token => notificationSetter.ForCommentAgreedAsync(comment, currentUserID, toasts, token), CancellationToken.None);
        }

        // Check achievements for user
        List<Toast> userToasts = [];
        await context.TryFollowUpAsync(logger, "Agree given achievements", comment.CommentID,
            async token => userToasts = await achievementService.EvaluateAsync(currentUserID, [AchievementMetric.AgreesGiven], token), CancellationToken.None);

        return Ok(new { agreesCount = await CountAgreesAsync(id), Toasts = userToasts });
    }

    /// <summary>
    /// 這則評論算不算每週任務：私人房間裡的評論與贊同不發虛擬 In 幣（Issue #396）
    /// </summary>
    /// <param name="commentId">CommentID</param>
    /// <param name="cancellationToken">取消權杖；評論已經存檔，呼叫端傳 <see cref="CancellationToken.None"/></param>
    /// <returns>不在私人房間裡時為 true</returns>
    private Task<bool> IsMissionEligibleAsync(int commentId, CancellationToken cancellationToken)
    {
        return context.Comments
            .WhereNotPrivate()
            .AnyAsync(c => c.CommentID == commentId, cancellationToken);
    }

    /// <summary>
    /// 目前的使用者能不能和這則評論互動：評論沒有被封鎖，所在的作品也公開
    /// </summary>
    /// <param name="commentId">CommentID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以互動時為 true</returns>
    private Task<bool> CanInteractAsync(int commentId, CancellationToken cancellationToken)
    {
        return context.Comments
            .WhereInteractable(userManager.GetUserId(User), DateTime.UtcNow)
            .AnyAsync(c => c.CommentID == commentId, cancellationToken);
    }

    /// <summary>
    /// 被封鎖的評論要留著處理違規與申訴，本人不能刪除，只有評論管理員可以
    /// </summary>
    /// <param name="comment">評論</param>
    /// <returns>沒有被封鎖，或目前的使用者是評論管理員時為 true</returns>
    private bool CanDeleteBlocked(Comment comment)
    {
        return !comment.Block || User.IsInRole(Authorization.Comment.Comments.CommentAdministratorsRole);
    }

    /// <summary>
    /// 計算留言的按讚數
    /// </summary>
    /// <param name="commentId">CommentID</param>
    /// <returns>按讚數</returns>
    private Task<int> CountAgreesAsync(int commentId)
    {
        return context.Agrees.CountAsync(a => a.CommentID == commentId);
    }

    /// <summary>
    /// 系列的核心讀者標記文字（Issue #340），例如「《北方王國》的核心讀者」
    /// </summary>
    /// <param name="seriesId">作品所屬的系列；不在系列裡時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>標記文字；作品不在系列裡或系列已刪除時為 null</returns>
    private async Task<string> GetCoreReaderLabelAsync(int? seriesId, CancellationToken cancellationToken)
    {
        return seriesId == null ? null : await coreReaderService.GetLabelAsync(seriesId.Value, cancellationToken);
    }

    /// <summary>
    /// 消毒要顯示的留言內容。沒有擲過骰的留言，再移除系統骰標記：
    /// 舊資料可能在修正前靠編輯偽造了擲骰標記，顯示時一律拿掉（Issue #301）。
    /// </summary>
    /// <param name="content">資料庫裡的留言內容</param>
    /// <param name="diceRolledCount">這則留言擲了幾顆骰子（<see cref="Comment.DiceRolledCount"/>）；0 表示沒有擲過骰</param>
    /// <returns>可以直接輸出的 HTML</returns>
    private static string SanitizeCommentContent(string content, int diceRolledCount)
    {
        var sanitized = CustomHtmlSanitizer.SanitizeHtml(content);
        return diceRolledCount > 0 ? sanitized : DiceHelper.RemoveSystemDiceMarkers(sanitized);
    }

    /// <summary>
    /// 介面擲骰的點數，給留言底下的骰子列顯示。
    /// 面數 0 的是舊版指令骰留下的空骰，不是真的擲出的骰子，不回傳。
    /// </summary>
    /// <param name="dices">這則留言的骰子；可以是 null</param>
    /// <returns>每顆骰子的點數與面數</returns>
    private static List<object> ToDiceDtos(ICollection<Dice> dices)
    {
        return dices?
            .Where(d => d.Sides > 0)
            .Select(d => new { d.Value, d.Sides })
            .ToList<object>() ?? [];
    }

    /// <summary>
    /// 剛送出的評論：留言者是作品所屬系列的核心讀者時，回傳標記文字
    /// </summary>
    /// <param name="comment">剛建立的評論</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>標記文字；不是核心讀者時為 null</returns>
    private async Task<string> GetNewCommentCoreReaderLabelAsync(Comment comment, CancellationToken cancellationToken)
    {
        int? seriesId = comment switch
        {
            { ArticleID: int articleId } => await context.Articles
                .Where(a => a.ArticleID == articleId)
                .Select(a => a.SeriesId)
                .FirstOrDefaultAsync(cancellationToken),
            { NovelID: int novelId } => await context.Novels
                .Where(n => n.NovelID == novelId)
                .Select(n => n.SeriesId)
                .FirstOrDefaultAsync(cancellationToken),
            { EpisodeID: int episodeId } => await context.Episodes
                .Where(e => e.EpisodeID == episodeId)
                .Select(e => e.Novel!.SeriesId)
                .FirstOrDefaultAsync(cancellationToken),
            _ => null,
        };

        if (seriesId == null || !await coreReaderService.IsCoreReaderAsync(seriesId.Value, comment.ProfileID, cancellationToken))
        {
            return null;
        }

        return await GetCoreReaderLabelAsync(seriesId, cancellationToken);
    }

    /// <summary>
    /// 在自己的章節留言開放安價，或在開放期間修改截止時間（Issue #403）
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="openDto">截止時間</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPut("{id}/anka")]
    [Authorize]
    public async Task<IActionResult> OpenAnkaAsync(int id, [FromBody] OpenAnkaDto openDto, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        // 同一個 API 也用來修改截止時間：原本就開放的只更新通知上的時間，不再通知一次（Issue #425）
        var isAlreadyOpen = await context.Comments.AnyAsync(c => c.CommentID == id && c.AnkaDeadline != null, cancellationToken);
        var result = await ankaService.OpenAsync(id, userId, openDto.Deadline!.Value, cancellationToken);
        if (result.Succeeded)
        {
            await (isAlreadyOpen
                ? notificationSetter.ForAnkaDeadlineChangedAsync(id, CancellationToken.None)
                : notificationSetter.ForAnkaOpenedAsync(id, CancellationToken.None));
        }

        return result.ToActionResult(this);
    }

    /// <summary>
    /// 提早截止安價（Issue #403）
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPost("{id}/anka/close")]
    [Authorize]
    public async Task<IActionResult> CloseAnkaAsync(int id, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await ankaService.CloseAsync(id, userId, cancellationToken);
        if (result.Succeeded)
        {
            await notificationSetter.ForAnkaDeadlineChangedAsync(id, CancellationToken.None);
        }

        return result.ToActionResult(this);
    }

    /// <summary>
    /// 截止後由作者過濾安價，網站從採用的安價擲骰抽出一則；名單與結果公開在留言底下（Issue #403）
    /// </summary>
    /// <param name="id">留言 ID</param>
    /// <param name="drawDto">每則安價的過濾結果</param>
    /// <param name="cancellationToken">取消權杖</param>
    [HttpPost("{id}/anka/draw")]
    [Authorize]
    public async Task<IActionResult> DrawAnkaAsync(int id, [FromBody] DrawAnkaDto drawDto, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var result = await ankaService.DrawAsync(id, userId, drawDto.Reviews, cancellationToken);
        return result.ToActionResult(this);
    }

    /// <summary>
    /// 封鎖或解除封鎖評論
    /// </summary>
    /// <param name="id">評論 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>切換後的封鎖狀態</returns>
    [HttpPost("{id}/block")]
    public async Task<IActionResult> ToggleBlockAsync(int id, CancellationToken cancellationToken)
    {
        var comment = await context.Comments.FindAsync([id], cancellationToken);
        if (comment == null)
        {
            return NotFound();
        }

        var isAuthorized = await authorizationService.AuthorizeAsync(User, comment, CommentOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // EF 只會更新有變動的欄位
        comment.Block = !comment.Block;
        await context.SaveChangesAsync(cancellationToken);

        return Ok(new { isBlocked = comment.Block });
    }
}