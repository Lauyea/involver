using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Controllers;

public class CastVoteApiViewModel
{
    public int VotingId { get; set; }
    public int OptionId { get; set; }
    public int Value { get; set; }
    public bool IsVirtual { get; set; }
}


[Route("api/v1/votings")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class VotingsApiController(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    IAchievementService achievementService,
    ICoinService coinService,
    IMissionService missionService,
    VotingEndService votingEndService,
    INotificationSetter notificationSetter,
    ILogger<VotingsApiController> logger) : ControllerBase
{
    /// <summary>
    /// 投票：檢查投票還能不能投、扣款並記錄這一票
    /// </summary>
    /// <param name="voteVM">投票、選項、票價與幣別</param>
    /// <param name="cancellationToken">取消權杖；只用在扣款之前的檢查</param>
    [HttpPost("cast")]
    public async Task<IActionResult> CastVoteAsync(CastVoteApiViewModel voteVM, CancellationToken cancellationToken = default)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized("請登入後再投票。");
        }

        var voter = await context.Profiles
            .Include(p => p.Missions)
            .FirstOrDefaultAsync(p => p.ProfileID == userId, cancellationToken);

        var voting = await context.Votings
            .FirstOrDefaultAsync(v => v.VotingID == voteVM.VotingId, cancellationToken);

        if (voter == null || voting == null)
        {
            return NotFound("找不到投票或使用者資料。");
        }

        // 投票所在的評論被封鎖時不能再投，已經投的票保留（Issue #426）
        if (voting.CommentID is { } commentId
            && await context.Comments.AnyAsync(c => c.CommentID == commentId && c.Block, cancellationToken))
        {
            return BadRequest("這場投票所在的評論已被封鎖，不能投票。");
        }

        // 過了期限或已經達到上限、只是還沒被排程結束的投票，先結束再拒絕這一票（Issue #295）。
        // 結束投票會寫入並通知投票者，不因讀者離開而中斷
        if (voting.End || await votingEndService.EndIfDueAsync(voting.VotingID, DateTime.UtcNow, CancellationToken.None))
        {
            return BadRequest("投票已經結束了。");
        }

        // 只查自己有沒有投過，不載入這個投票的所有選票
        bool alreadyVoted = await context.Votes
            .AnyAsync(v => v.OwnerID == userId && v.NormalOption.VotingID == voting.VotingID, cancellationToken);
        if (alreadyVoted)
        {
            return BadRequest("您已經投過票了。");
        }

        var option = await context.NormalOptions.FindAsync([voteVM.OptionId], cancellationToken);
        if (option == null || option.VotingID != voteVM.VotingId)
        {
            return NotFound("找不到投票選項。");
        }

        int voteValue = voteVM.Value;

        // 只有自由投票能自訂票價，和下面分潤比例的判斷一致
        if (voting.Policy != PolicyType.Liberty)
        {
            voteValue = voting.Threshold;
        }

        if (voteValue < voting.Threshold)
        {
            return BadRequest($"票價至少需要 {voting.Threshold} In幣。");
        }

        // 負數的票價會讓扣款變成加值
        if (voteValue < 0)
        {
            return BadRequest("票價不能是負數。");
        }

        // 票價設為 0 的投票是免費投票：所有人都可以投，不扣 In 幣、不計收益
        bool isFreeVote = voteValue == 0;

        // 只能投公開的章節，私人房間只有作者與成員可以（Issue #396）；排定中、尚未發布的章節連作者也不能投票（Issue #270）
        var nowUtc = DateTime.UtcNow;
        var episode = await context.Episodes
            .WhereInteractable(userId, nowUtc)
            .WherePublished(nowUtc)
            .FirstOrDefaultAsync(e => e.EpisodeID == voting.EpisodeID, cancellationToken);
        if (episode == null)
        {
            return NotFound("找不到章節資料。");
        }

        var novel = await context.Novels.FindAsync([episode.NovelID], cancellationToken);
        if (novel == null)
        {
            return NotFound("找不到小說資料。");
        }

        // 從這裡開始扣款並記錄這一票，不因讀者離開而中斷，所以都不傳 cancellationToken
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken.None);

        if (isFreeVote)
        {
            // 免費投票沒有扣款，改用不改值的 UPDATE 鎖住投票者的資料列，下面的重新檢查才擋得住重複送出
            await context.Profiles
                .Where(p => p.ProfileID == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.UsedCoins, p => p.UsedCoins), CancellationToken.None);
        }
        else
        {
            // Deduct coins
            var voteInfo = new CoinTransactionInfo(
                CoinTransactionType.Vote,
                CoinReferenceType.Voting,
                voting.VotingID.ToString(),
                CounterpartyProfileId: novel.ProfileID);
            if (!await coinService.TrySpendAsync(userId, voteValue, voteInfo, voteVM.IsVirtual, CancellationToken.None))
            {
                return BadRequest(voteVM.IsVirtual ? "虛擬In幣餘額不足。" : "實體In幣餘額不足。");
            }
        }

        // 扣款（或上面的鎖定）會鎖住投票者的資料列直到交易結束，在這之後重新檢查才擋得住重複送出的投票
        bool votedConcurrently = await context.Votes
            .AnyAsync(v => v.OwnerID == userId && v.NormalOption.VotingID == voting.VotingID, CancellationToken.None);
        if (votedConcurrently)
        {
            return BadRequest("您已經投過票了。");
        }

        // 前面的檢查之後，投票可能已經過了期限、達到上限或被結束。把還能不能投放進 UPDATE 的條件，
        // 同時送出的票會依序更新這一列，後到的看得到前一票的結果；沒有更新到就不提交，扣款一併還原
        var openVoting = context.Votings.Where(v => v.VotingID == voting.VotingID);
        openVoting = voting is { Limit: LimitType.Time, DeadLine: null }
            ? openVoting.Where(v => !v.End) // 以前建立、沒有期限的限時投票，沒有結束就還能投
            : openVoting.WhereOpen(DateTime.Now);
        int counted = await openVoting
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.TotalCoins, v => v.TotalCoins + voteValue)
                .SetProperty(v => v.TotalNumber, v => v.TotalNumber + 1), CancellationToken.None);
        if (counted == 0)
        {
            return BadRequest("投票已經結束了。");
        }

        // 記錄投票時間與幣別：作者看得到票的來源，排行與異常偵測也靠它判斷新帳號的虛擬 In 幣（Issue #327）
        var newVote = new Vote
        {
            OwnerID = userId,
            NormalOptionID = voteVM.OptionId,
            Value = voteValue,
            CreatedAt = DateTime.UtcNow,
            CoinType = isFreeVote ? null : voteVM.IsVirtual ? CoinType.Virtual : CoinType.Real,
        };
        context.Votes.Add(newVote);

        // Mission check：任務旗標與獎勵由任務服務原子更新，不經過 voter 的追蹤實體
        var missionMessage = string.Empty;
        string missionUrl = null;
        // 免費投票不算每週任務：否則作者可以在自己的章節開免費投票，每週零成本領 In 幣。私人房間裡的投票也不算（Issue #396）
        if (!isFreeVote && novel.Visibility == NovelVisibility.Public && await missionService.CompleteAsync(userId, MissionType.Vote, CancellationToken.None))
        {
            missionMessage = MissionMessages.Completed(MissionType.Vote);
            // 前端用這個網址在通知裡附上「查看任務」
            missionUrl = Url?.Page("/Profile/Achievements", pageHandler: null, values: new { area = "Identity" }, protocol: null, host: null, fragment: MissionMessages.Fragment);
        }

        // Update option total
        await context.NormalOptions
            .Where(o => o.NormalOptionID == option.NormalOptionID)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.TotalCoins, o => o.TotalCoins + voteValue), CancellationToken.None);

        if (isFreeVote)
        {
            await context.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            await TryEndVotingAsync(voting.VotingID, CancellationToken.None);

            List<Toast> freeVoteToasts = [];
            await context.TryFollowUpAsync(logger, "Vote achievements", voting.VotingID,
                async token => freeVoteToasts = await achievementService.EvaluateAsync(userId, [AchievementMetric.VotesCast], token), CancellationToken.None);
            return Ok(new { Toasts = freeVoteToasts, MissionMessage = missionMessage, MissionUrl = missionUrl });
        }

        await coinService.AddNovelCoinsAsync(novel.NovelID, voteValue, CancellationToken.None);

        // 只有讀者用實體 In 幣投的票才分潤；作者投自己的創作不產生收入
        if (!voteVM.IsVirtual && novel.ProfileID != userId)
        {
            decimal shareRatio = (voting.Policy == PolicyType.Liberty) ? Parameters.LibertyShareRatio : Parameters.EqualityShareRatio;
            await coinService.AddCreatorIncomeAsync(
                novel.ProfileID,
                voteValue * shareRatio,
                new CoinTransactionInfo(
                    CoinTransactionType.RevenueShare,
                    CoinReferenceType.Voting,
                    voting.VotingID.ToString(),
                    CounterpartyProfileId: userId,
                    Note: "投票分潤"),
                CancellationToken.None);
        }

        // Update Involving
        var involving = await context.Involvings
            .FirstOrDefaultAsync(i => i.NovelID == novel.NovelID && i.InvolverID == userId, CancellationToken.None);
        if (involving != null)
        {
            involving.Value = voteValue;
            involving.MonthlyValue += voteValue;
            involving.TotalValue += voteValue;
            involving.LastTime = DateTime.Now;
        }
        else
        {
            var newInvolving = new Involving
            {
                Value = voteValue,
                MonthlyValue = voteValue,
                TotalValue = voteValue,
                LastTime = DateTime.Now,
                InvolverID = userId,
                NovelID = novel.NovelID
            };
            context.Involvings.Add(newInvolving);
        }

        await context.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);

        // 這一票達到票數或 In 幣上限時，投票就在這裡結束並通知投票者（Issue #295）
        await TryEndVotingAsync(voting.VotingID, CancellationToken.None);

        // 成就服務會用同一個 DbContext 修改 voter，必須先清掉舊的餘額，避免以舊值覆寫
        context.ChangeTracker.Clear();

        // 票已經 commit，成就失敗只記錄，不讓讀者以為投票失敗。用 In 幣投票同時也是贊助作者（上面會建立或更新 Involving）
        List<Toast> toasts = [];
        await context.TryFollowUpAsync(logger, "Vote achievements", voting.VotingID, async token => toasts = await achievementService.EvaluateAsync(
            userId,
            [AchievementMetric.VotesCast, AchievementMetric.CoinsSpentOnVotes, .. AchievementTriggers.Sponsored],
            token), CancellationToken.None);
        await context.TryFollowUpAsync(logger, "Voted author achievements", voting.VotingID,
            token => achievementService.EvaluateAsync(novel.ProfileID, AchievementTriggers.NovelSponsorshipReceived, token), CancellationToken.None);

        return Ok(new { Toasts = toasts, MissionMessage = missionMessage, MissionUrl = missionUrl });
    }

    /// <summary>
    /// 這一票達到票數或 In 幣上限時結束投票並通知投票者。票已經 commit，失敗時只記錄，讓排程下次再結束，
    /// 不讓讀者以為投票失敗；也不傳 RequestAborted，讀者關掉頁面時仍把結束做完
    /// </summary>
    /// <param name="votingId">投票 ID</param>
    /// <param name="cancellationToken">取消權杖；呼叫端傳 <see cref="CancellationToken.None"/>，票已經 commit，不因讀者離開而中斷</param>
    private async Task TryEndVotingAsync(int votingId, CancellationToken cancellationToken)
    {
        try
        {
            await votingEndService.EndIfDueAsync(votingId, DateTime.UtcNow, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ending voting {VotingId} after a vote failed; the scheduled job will retry.", votingId);
        }
    }

    /// <summary>
    /// 章節作者新增投票。帶 <see cref="CreateVotingViewModel.CommentId"/> 時放在作者自己的那則評論裡，否則是章節投票（Issue #426）
    /// </summary>
    /// <param name="votingVM">投票的設定與選項</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>建立的投票</returns>
    [MemberWriteGroup(MemberWriteGroup.Publish)]
    [HttpPost]
    public async Task<ActionResult<Voting>> CreateVotingAsync(CreateVotingViewModel votingVM, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (votingVM.Threshold < 0)
        {
            return BadRequest("票價不能是負數；設為 0 代表免費投票。");
        }

        // 免費投票不會累積 In 幣，限值的投票會永遠到不了上限而無法結束
        if (votingVM.Threshold == 0 && votingVM.Limit == LimitType.Value)
        {
            return BadRequest("免費投票（票價 0）不能使用限值，請改用限時或限量。");
        }

        // JSON 的數字列舉可以是沒有定義的值
        if (!Enum.IsDefined(votingVM.Policy))
        {
            return BadRequest("不支援的投票政策。");
        }

        // Validation for LimitType
        switch (votingVM.Limit)
        {
            case LimitType.Time:
                // 沒有期限的限時投票永遠不會結束
                if (votingVM.DeadLine == null)
                {
                    return BadRequest("限時投票必須設定截止日期。");
                }
                if (votingVM.DeadLine <= DateTime.Now)
                {
                    return BadRequest("截止日期必須在未來。");
                }
                votingVM.NumberLimit = null;
                votingVM.CoinLimit = null;
                break;
            case LimitType.Number:
                if (votingVM.NumberLimit == null || votingVM.NumberLimit < Parameters.VotingNumberLimitMin)
                {
                    return BadRequest($"數量限制必須為 {Parameters.VotingNumberLimitMin} 或更大。");
                }
                votingVM.DeadLine = null; // No time limit
                votingVM.CoinLimit = null;
                break;
            case LimitType.Value:
                if (votingVM.CoinLimit == null || votingVM.CoinLimit <= Parameters.VotingCoinLimitMin)
                {
                    return BadRequest($"In幣限額必須大於 {Parameters.VotingCoinLimitMin}。");
                }
                votingVM.DeadLine = null; // No time limit
                votingVM.NumberLimit = null;
                break;
            default:
                return BadRequest("Invalid limit type.");
        }

        var profile = await context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == userManager.GetUserId(User), cancellationToken);

        if (profile == null)
        {
            return Unauthorized();
        }

        // 只有章節的作者能在這一章舉辦投票（Issue #403），和章節頁顯示「新增投票」按鈕的條件一致
        var episode = await context.Episodes
            .WhereInteractable(profile.ProfileID, DateTime.UtcNow)
            .Where(e => e.EpisodeID == votingVM.EpisodeId)
            .Select(e => new { e.OwnerID })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return NotFound("找不到章節。");
        }

        if (episode.OwnerID != profile.ProfileID)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "只有章節的作者可以舉辦投票。");
        }

        // Server-side check to enforce policy for non-professional users
        if (!profile.Professional)
        {
            votingVM.Policy = PolicyType.Equality;
        }

        var voting = new Voting
        {
            EpisodeID = votingVM.EpisodeId,
            CommentID = votingVM.CommentId,
            OwnerID = profile.ProfileID,
            Title = votingVM.Title,
            Policy = votingVM.Policy,
            Limit = votingVM.Limit,
            Threshold = votingVM.Threshold,
            NumberLimit = votingVM.NumberLimit,
            CoinLimit = votingVM.CoinLimit,
            DeadLine = votingVM.DeadLine,
            CreateTime = DateTime.Now,
            End = false
        };

        var validOptions = (votingVM.Options ?? []).Where(o => !string.IsNullOrWhiteSpace(o.Content)).ToList();

        if (validOptions.Count < 2)
        {
            return BadRequest("至少需要兩個選項。");
        }

        foreach (var optionVM in validOptions)
        {
            if (optionVM.Content.Length < 2)
            {
                return BadRequest("選項內容必須至少包含 2 個字元。");
            }

            var option = new NormalOption
            {
                Content = optionVM.Content,
                Voting = voting
            };
            context.NormalOptions.Add(option);
        }

        context.Votings.Add(voting);

        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            if (votingVM.CommentId is { } commentId
                && await CheckVotingCommentAsync(commentId, votingVM.EpisodeId, profile.ProfileID, cancellationToken) is { } error)
            {
                return error;
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // 作者在評論裡開了新的投票：和開放安價一樣馬上通知讀者（Issue #425、#426）。投票已經存檔，不因作者離開頁面而中斷
        if (voting.CommentID is { } votingCommentId)
        {
            await TryNotifyVotingOpenedAsync(votingCommentId, CancellationToken.None);
        }

        // 投票已經存檔，成就失敗只記錄；回報失敗會讓作者重送，多出一場投票
        List<Toast> toasts = [];
        await context.TryFollowUpAsync(logger, "Voting achievements", voting.VotingID,
            async token => toasts = await achievementService.EvaluateAsync(profile.ProfileID, [AchievementMetric.VotingsHosted], token), CancellationToken.None);

        var result = new
        {
            voting.VotingID,
            voting.CommentID,
            voting.Title,
            voting.Policy,
            voting.Limit,
            voting.Threshold,
            voting.NumberLimit,
            voting.CoinLimit,
            voting.DeadLine,
            voting.End,
            TotalCoins = 0,
            TotalNumber = 0,
            Options = voting.NormalOptions.Select(o => new
            {
                o.NormalOptionID,
                o.Content,
                TotalCoins = 0,
                VotesCount = 0
            }),
            Voted = false,
            Toasts = toasts,
        };

        // Return the created voting with a 201 status code
        return Created($"/api/v1/votings/ByEpisode/{voting.EpisodeID}", result);
    }

    /// <summary>
    /// 通知讀者作者開了新的投票。投票已經 commit，失敗時只記錄，不讓作者以為建立失敗而重送
    /// </summary>
    /// <param name="commentId">投票所在的評論 ID</param>
    /// <param name="cancellationToken">取消權杖；呼叫端傳 <see cref="CancellationToken.None"/>，不因作者離開頁面而中斷</param>
    private async Task TryNotifyVotingOpenedAsync(int commentId, CancellationToken cancellationToken)
    {
        try
        {
            await notificationSetter.ForVotingOpenedAsync(commentId, cancellationToken);
        }
        catch (Exception ex)
        {
            // 還沒寫入的通知留在 DbContext 裡，之後檢查成就時的 SaveChanges 會再寫一次、再失敗一次
            context.ChangeTracker.Clear();
            logger.LogError(ex, "Notifying readers about the voting on comment {CommentId} failed.", commentId);
        }
    }

    /// <summary>
    /// 鎖住要放投票的評論，再檢查能不能新增投票：屬於這一章、是作者自己的、沒有被封鎖、沒有開放安價，也還沒有投票（Issue #426）。
    /// 要在交易裡呼叫：開放安價與刪除評論也會先鎖同一則評論，同時送出時只有一個會成功
    /// </summary>
    /// <param name="commentId">評論 ID</param>
    /// <param name="episodeId">投票的章節 ID</param>
    /// <param name="authorId">章節作者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>不能新增時的回應；可以新增時為 null</returns>
    private async Task<ActionResult> CheckVotingCommentAsync(int commentId, int episodeId, string authorId, CancellationToken cancellationToken)
    {
        await context.LockCommentAsync(commentId, cancellationToken);

        var comment = await context.Comments
            .Where(c => c.CommentID == commentId)
            .Select(c => new { c.EpisodeID, c.ProfileID, c.Block, HasAnka = c.AnkaDeadline != null, HasVoting = c.Voting != null })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (comment?.EpisodeID != episodeId)
        {
            return NotFound("這一章找不到這則評論。");
        }

        if (comment.ProfileID != authorId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "只能在自己的評論新增投票。");
        }

        if (comment.Block)
        {
            return BadRequest("這則評論已被封鎖，不能新增投票。");
        }

        if (comment.HasAnka)
        {
            return Conflict("這則評論已經開放安價，不能再新增投票。");
        }

        return comment.HasVoting ? Conflict("這則評論已經有投票了。") : null;
    }

    /// <summary>
    /// 取得一章的投票，由新到舊；章節投票與評論投票都包含，用 <c>CommentID</c> 分辨（Issue #426）。
    /// 所在評論被封鎖的投票不列出
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投票；章節不存在，或目前的使用者看不到時 404</returns>
    [HttpGet("ByEpisode/{episodeId}")]
    [AllowAnonymous]
    public async Task<ActionResult<IEnumerable<object>>> GetByEpisodeIdAsync(int episodeId, CancellationToken cancellationToken = default)
    {
        var userId = userManager.GetUserId(User);

        var isReadable = await context.Episodes
            .WhereReadable(User.ToContentViewer(userId), DateTime.UtcNow)
            .AnyAsync(e => e.EpisodeID == episodeId, cancellationToken);
        if (!isReadable)
        {
            return NotFound();
        }

        var votings = await context.Votings
            .Include(v => v.NormalOptions)
            .Where(v => v.EpisodeID == episodeId)
            .WhereCommentNotBlocked()
            .OrderByDescending(v => v.VotingID)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 章節沒有投票是正常狀態，回傳空陣列（回 404 會讓瀏覽器 console 出現錯誤）
        if (votings.Count == 0)
        {
            return Ok(Array.Empty<object>());
        }

        var optionIds = votings
            .SelectMany(v => v.NormalOptions)
            .Select(o => o.NormalOptionID)
            .ToList();

        // 票數在資料庫端計算，不載入每一張票
        // 被撤銷的票不算票數
        var voteCounts = await context.Votes
            .Where(vote => vote.NormalOptionID != null && optionIds.Contains(vote.NormalOptionID.Value))
            .Where(vote => vote.RevokedAt == null)
            .GroupBy(vote => vote.NormalOptionID.Value)
            .Select(g => new { OptionId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OptionId, x => x.Count, cancellationToken);

        var votedOptionIds = new HashSet<int>();

        if (userId != null)
        {
            var votedIds = await context.Votes
                .Where(vote => vote.OwnerID == userId
                    && vote.NormalOptionID != null
                    && optionIds.Contains(vote.NormalOptionID.Value))
                .Select(vote => vote.NormalOptionID.Value)
                .Distinct()
                .ToListAsync(cancellationToken);

            votedOptionIds = [.. votedIds];
        }

        // 依這場投票寫成的章節（Issue #403）：投票結束後在投票區連過去。一場投票只對應一個章節，
        // 舊資料有兩章標記同一場時取較早的；已刪除或還沒發布的章節不顯示
        var votingIds = votings.Select(v => v.VotingID).ToList();
        var nowUtc = DateTime.UtcNow;
        var basedOnEpisodes = (await context.Episodes
                .Where(e => e.BasedOnVotingID != null && votingIds.Contains(e.BasedOnVotingID.Value))
                .Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc))
                .OrderBy(e => e.EpisodeID)
                .Select(e => new { VotingId = e.BasedOnVotingID.Value, e.EpisodeID, e.Title })
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .DistinctBy(e => e.VotingId)
            .ToDictionary(e => e.VotingId, e => new { e.EpisodeID, e.Title });

        var now = DateTime.Now;
        int GetVotesCount(int optionId) => voteCounts.TryGetValue(optionId, out var count) ? count : 0;

        var result = votings.Select(v => new
        {
            v.VotingID,
            v.CommentID,
            v.Title,
            v.Policy,
            v.Limit,
            v.Threshold,
            v.NumberLimit,
            v.CoinLimit,
            v.DeadLine,
            // 過了期限、排程還沒結束的投票也算截止，畫面不會顯示還能投
            End = CountdownHelper.IsVotingEnded(v.End, v.Limit, v.DeadLine, now),
            RemainingMilliseconds = CountdownHelper.GetVotingRemainingMilliseconds(v.End, v.Limit, v.DeadLine, now),
            TotalCoins = v.NormalOptions.Sum(o => o.TotalCoins),
            TotalNumber = v.NormalOptions.Sum(o => GetVotesCount(o.NormalOptionID)),
            Options = v.NormalOptions.Select(o => new
            {
                o.NormalOptionID,
                o.Content,
                TotalCoins = o.TotalCoins,
                VotesCount = GetVotesCount(o.NormalOptionID),
                // 自己投的選項：分享投票時，分享文字帶上自己的選擇（Issue #298）
                Mine = votedOptionIds.Contains(o.NormalOptionID)
            }),
            Voted = v.NormalOptions.Any(o => votedOptionIds.Contains(o.NormalOptionID)),
            BasedOnEpisode = basedOnEpisodes.GetValueOrDefault(v.VotingID),
        });

        return Ok(result);
    }
}