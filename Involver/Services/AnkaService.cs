#nullable enable

using System.Security.Cryptography;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Api;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 開放安價（Issue #403）：作者在自己的章節留言開放安價，讀者回覆時標記安價，
/// 截止後作者過濾並由網站擲骰抽選，名單與結果公開在留言底下。
/// </summary>
public interface IAnkaService
{
    /// <summary>
    /// 目前的時間（伺服器時間），和投票期限用同一種時間
    /// </summary>
    DateTime Now { get; }

    /// <summary>
    /// 使用者是不是這個章節所屬作品的作者，只有作者能開放安價
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="userId">使用者 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<bool> IsEpisodeAuthorAsync(int episodeId, string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 開放安價，或在開放期間修改截止時間。已經有投票的留言不能開放安價（Issue #426）
    /// </summary>
    /// <param name="commentId">作者自己的章節留言</param>
    /// <param name="userId">目前的使用者</param>
    /// <param name="deadline">新的截止時間，要晚於現在</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<AnkaResult> OpenAsync(int commentId, string userId, DateTime deadline, CancellationToken cancellationToken = default);

    /// <summary>
    /// 提早截止安價：截止時間改成現在
    /// </summary>
    /// <param name="commentId">開放安價的留言</param>
    /// <param name="userId">目前的使用者</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<AnkaResult> CloseAsync(int commentId, string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 檢查讀者能不能在這則留言底下提出安價：還在開放期間、不是作者、還沒提過。
    /// 要在交易裡先鎖住留言再呼叫，並在同一個交易存檔，截止與抽選才不會插在檢查和存檔之間
    /// </summary>
    /// <param name="commentId">開放安價的留言</param>
    /// <param name="userId">提出安價的讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<AnkaResult> CanSubmitAsync(int commentId, string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 安價回覆是否已經鎖住：截止後不能編輯或刪除，管理員也一樣，違規內容改用封鎖處理。
    /// 和 <see cref="CanSubmitAsync"/> 一樣，要先鎖住留言再呼叫，並在同一個交易存檔
    /// </summary>
    /// <param name="message">回覆</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<bool> IsMessageLockedAsync(Message message, CancellationToken cancellationToken = default);

    /// <summary>
    /// 開放安價的留言是否已經鎖住：截止後有安價時不能刪除，否則底下的安價會一起被刪掉
    /// </summary>
    /// <param name="comment">留言；刪除前要先鎖住並重新讀取，才是目前的截止時間</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<bool> IsCommentLockedAsync(Comment comment, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者過濾並抽選：依送出順序替採用的安價編號，擲一顆面數等於採用則數的骰子抽出一則。抽選後不能重抽或修改
    /// </summary>
    /// <param name="commentId">開放安價的留言</param>
    /// <param name="userId">目前的使用者</param>
    /// <param name="reviews">每則安價的過濾結果；沒有列出的視為不採用</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task<AnkaResult> DrawAsync(int commentId, string userId, IReadOnlyCollection<AnkaReviewDto> reviews, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得留言上要顯示的安價狀態
    /// </summary>
    /// <param name="comments">一頁留言；沒有開放安價的會略過</param>
    /// <param name="currentUserId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>以留言 ID 為鍵的安價狀態</returns>
    Task<Dictionary<int, AnkaSummaryDto>> GetSummariesAsync(IReadOnlyCollection<Comment> comments, string? currentUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得一章裡所有開放過安價的留言，依留言順序排列，以及作者最新的評論；已封鎖的留言不列出（Issue #420、#425）
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="viewer">觀看者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>安價列表；章節不存在，或觀看者看不到時為 null</returns>
    Task<EpisodeAnkaListDto?> GetEpisodeAnkasAsync(int episodeId, ContentViewer viewer, CancellationToken cancellationToken = default);
}

/// <summary>
/// 安價操作失敗的種類，由 API 對應成 HTTP 狀態碼
/// </summary>
public enum AnkaOutcome
{
    /// <summary>成功</summary>
    Success,
    /// <summary>找不到留言</summary>
    NotFound,
    /// <summary>不是作者</summary>
    Forbidden,
    /// <summary>請求內容或時機不對</summary>
    Invalid,
    /// <summary>已經抽選或已經提過安價</summary>
    Conflict
}

/// <summary>
/// 安價操作的結果
/// </summary>
/// <param name="Outcome">結果種類</param>
/// <param name="Error">失敗時給使用者看的說明</param>
public sealed record AnkaResult(AnkaOutcome Outcome, string? Error = null)
{
    /// <summary>
    /// 成功的結果
    /// </summary>
    public static AnkaResult Ok { get; } = new(AnkaOutcome.Success);

    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => Outcome == AnkaOutcome.Success;
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="timeProvider">目前時間</param>
public class AnkaService(ApplicationDbContext context, TimeProvider timeProvider) : IAnkaService
{
    /// <summary>
    /// 顯示時間的格式
    /// </summary>
    private const string DisplayFormat = "yyyy/MM/dd HH:mm";

    /// <summary>
    /// 章節的安價列表顯示留言開頭的幾個字
    /// </summary>
    private const int EpisodeAnkaPreviewLength = 40;

    /// <summary>
    /// 抽選後採用的安價編號：依回覆 ID 排序，從 1 開始
    /// </summary>
    /// <param name="ankas">同一則留言底下的安價回覆</param>
    /// <returns>以回覆 ID 為鍵的編號；沒有採用的不在裡面</returns>
    public static Dictionary<int, int> NumberAdopted(IEnumerable<Message> ankas) => ankas
        .Where(m => m.IsAnkaAdopted == true)
        .OrderBy(m => m.MessageID)
        .Select((m, index) => (m.MessageID, Number: index + 1))
        .ToDictionary(x => x.MessageID, x => x.Number);

    /// <inheritdoc />
    public DateTime Now => timeProvider.GetLocalNow().DateTime;

    /// <inheritdoc />
    public Task<bool> IsEpisodeAuthorAsync(int episodeId, string userId, CancellationToken cancellationToken = default)
    {
        return context.Episodes
            .AnyAsync(e => e.EpisodeID == episodeId && e.Novel!.ProfileID == userId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AnkaResult> OpenAsync(int commentId, string userId, DateTime deadline, CancellationToken cancellationToken = default)
    {
        var comment = await context.Comments.FirstOrDefaultAsync(c => c.CommentID == commentId, cancellationToken);
        var check = await CheckAuthorAsync(comment, userId, cancellationToken);
        if (!check.Succeeded)
        {
            return check;
        }

        // 同一則留言不能同時開安價和投票（Issue #426）：新增投票也會先鎖同一則留言，同時送出時只有一個會成功
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAndReloadAsync(comment!, cancellationToken))
        {
            return new AnkaResult(AnkaOutcome.NotFound);
        }

        if (comment!.AnkaDrawnAt != null)
        {
            return new AnkaResult(AnkaOutcome.Conflict, "已經抽選的安價不能再開放。");
        }

        // 截止後安價就固定了，不能再延長，否則已經鎖住的安價又能修改
        if (comment.AnkaDeadline != null && comment.AnkaDeadline <= Now)
        {
            return new AnkaResult(AnkaOutcome.Conflict, "安價已經截止，不能再修改截止時間。");
        }

        if (deadline <= Now)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "截止時間要晚於現在。");
        }

        if (await context.Votings.AnyAsync(v => v.CommentID == commentId, cancellationToken))
        {
            return new AnkaResult(AnkaOutcome.Conflict, "這則評論已經有投票，不能再開放安價。");
        }

        comment.AnkaDeadline = deadline;
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AnkaResult.Ok;
    }

    /// <inheritdoc />
    public async Task<AnkaResult> CloseAsync(int commentId, string userId, CancellationToken cancellationToken = default)
    {
        var comment = await context.Comments.FirstOrDefaultAsync(c => c.CommentID == commentId, cancellationToken);
        var check = await CheckAuthorAsync(comment, userId, cancellationToken);
        if (!check.Succeeded)
        {
            return check;
        }

        if (comment!.AnkaDeadline == null || comment.AnkaDeadline <= Now)
        {
            return new AnkaResult(AnkaOutcome.Conflict, "這則留言沒有開放中的安價。");
        }

        comment.AnkaDeadline = Now;
        await context.SaveChangesAsync(cancellationToken);
        return AnkaResult.Ok;
    }

    /// <inheritdoc />
    public async Task<AnkaResult> CanSubmitAsync(int commentId, string userId, CancellationToken cancellationToken = default)
    {
        var comment = await context.Comments
            .Where(c => c.CommentID == commentId)
            .Select(c => new { c.ProfileID, c.AnkaDeadline })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        if (comment == null)
        {
            return new AnkaResult(AnkaOutcome.NotFound);
        }

        if (comment.AnkaDeadline == null)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "這則留言沒有開放安價。");
        }

        if (comment.AnkaDeadline <= Now)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "安價已截止。");
        }

        if (comment.ProfileID == userId)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "作者不能提出安價。");
        }

        if (await context.Messages.AnyAsync(m => m.CommentID == commentId && m.ProfileID == userId && m.IsAnka, cancellationToken))
        {
            return new AnkaResult(AnkaOutcome.Conflict, "你已經提過安價了，每人一則。");
        }

        return AnkaResult.Ok;
    }

    /// <inheritdoc />
    public async Task<bool> IsMessageLockedAsync(Message message, CancellationToken cancellationToken = default)
    {
        if (!message.IsAnka)
        {
            return false;
        }

        var deadline = await context.Comments
            .Where(c => c.CommentID == message.CommentID)
            .Select(c => c.AnkaDeadline)
            .FirstOrDefaultAsync(cancellationToken);

        return deadline != null && deadline <= Now;
    }

    /// <inheritdoc />
    public async Task<bool> IsCommentLockedAsync(Comment comment, CancellationToken cancellationToken = default)
    {
        if (comment.AnkaDeadline == null || comment.AnkaDeadline > Now)
        {
            return false;
        }

        return await context.Messages.AnyAsync(m => m.CommentID == comment.CommentID && m.IsAnka, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AnkaResult> DrawAsync(int commentId, string userId, IReadOnlyCollection<AnkaReviewDto> reviews, CancellationToken cancellationToken = default)
    {
        var comment = await context.Comments.FirstOrDefaultAsync(c => c.CommentID == commentId, cancellationToken);
        var check = await CheckAuthorAsync(comment, userId, cancellationToken);
        if (!check.Succeeded)
        {
            return check;
        }

        // 鎖住之後才檢查狀態、讀取安價：延長截止時間與安價的異動也會先鎖同一則留言，兩個抽選同時送出時只有一個會成功
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAndReloadAsync(comment!, cancellationToken))
        {
            return new AnkaResult(AnkaOutcome.NotFound);
        }

        if (comment!.AnkaDeadline == null)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "這則留言沒有開放安價。");
        }

        if (comment.AnkaDeadline > Now)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "安價還沒截止，截止後才能抽選。");
        }

        if (comment.AnkaDrawnAt != null)
        {
            return new AnkaResult(AnkaOutcome.Conflict, "已經抽選過了。");
        }

        var ankas = await context.Messages
            .Where(m => m.CommentID == commentId && m.IsAnka)
            .OrderBy(m => m.MessageID)
            .ToListAsync(cancellationToken);

        var reviewById = new Dictionary<int, AnkaReviewDto>();
        foreach (var review in reviews)
        {
            if (!ankas.Any(m => m.MessageID == review.MessageId) || !reviewById.TryAdd(review.MessageId, review))
            {
                return new AnkaResult(AnkaOutcome.Invalid, "過濾結果裡有不屬於這次安價的回覆。");
            }

            if (review.Note?.Trim().Length > Parameters.AnkaReviewNoteLength)
            {
                return new AnkaResult(AnkaOutcome.Invalid, $"備註與理由最多 {Parameters.AnkaReviewNoteLength} 個字。");
            }
        }

        foreach (var anka in ankas)
        {
            bool adopted = reviewById.TryGetValue(anka.MessageID, out var review) && review.Adopted;
            if (adopted && anka.Block)
            {
                return new AnkaResult(AnkaOutcome.Invalid, "已封鎖的安價不能採用。");
            }

            anka.IsAnkaAdopted = adopted;
            anka.AnkaReviewNote = string.IsNullOrWhiteSpace(review?.Note) ? null : review.Note.Trim();
        }

        var adoptedAnkas = ankas.Where(m => m.IsAnkaAdopted == true).ToList();
        if (adoptedAnkas.Count == 0)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "至少要採用一則安價。");
        }

        // 用不可預測的亂數擲 1D(採用則數)，點數就是抽中的編號
        int drawnNumber = RandomNumberGenerator.GetInt32(1, adoptedAnkas.Count + 1);
        adoptedAnkas[drawnNumber - 1].IsAnkaDrawn = true;

        comment.AnkaDrawnAt = Now;
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AnkaResult.Ok;
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, AnkaSummaryDto>> GetSummariesAsync(IReadOnlyCollection<Comment> comments, string? currentUserId, CancellationToken cancellationToken = default)
    {
        var ankaComments = comments.Where(c => c.AnkaDeadline != null).ToList();
        if (ankaComments.Count == 0)
        {
            return [];
        }

        var commentIds = ankaComments.Select(c => c.CommentID).ToList();
        var ankasByComment = (await context.Messages
            .Include(m => m.Profile)
            .Where(m => commentIds.Contains(m.CommentID) && m.IsAnka)
            .OrderBy(m => m.MessageID)
            .AsNoTracking()
            .ToListAsync(cancellationToken))
            .GroupBy(m => m.CommentID)
            .ToDictionary(g => g.Key, g => g.ToList());

        var now = Now;
        var summaries = new Dictionary<int, AnkaSummaryDto>();
        foreach (var comment in ankaComments)
        {
            var ankas = ankasByComment.TryGetValue(comment.CommentID, out var list) ? list : [];
            var deadline = comment.AnkaDeadline!.Value;
            var summary = new AnkaSummaryDto
            {
                Deadline = deadline.ToString(DisplayFormat),
                DeadlineInput = deadline.ToString("yyyy-MM-ddTHH:mm"),
                RemainingMilliseconds = CountdownHelper.GetRemainingMilliseconds(deadline, now),
                IsOpen = deadline > now,
                Count = ankas.Count,
                HasCurrentUserAnka = currentUserId != null && ankas.Any(m => m.ProfileID == currentUserId),
                CanManage = currentUserId != null && currentUserId == comment.ProfileID,
                IsDrawn = comment.AnkaDrawnAt != null
            };

            // 抽選之前只公開則數，抽選後才公開名單與擲骰結果
            if (summary.IsDrawn)
            {
                var numbers = NumberAdopted(ankas);
                summary.DrawnAt = comment.AnkaDrawnAt!.Value.ToString(DisplayFormat);
                summary.Sides = numbers.Count;
                summary.RejectedCount = ankas.Count(m => m.IsAnkaAdopted != true);
                summary.Entries = [.. ankas
                    .Where(m => numbers.ContainsKey(m.MessageID))
                    .Select(m => new AnkaEntryDto
                    {
                        Number = numbers[m.MessageID],
                        MessageId = m.MessageID,
                        UserName = m.Profile?.UserName,
                        Content = m.Block ? null : m.Content,
                        Note = m.AnkaReviewNote,
                        IsBlocked = m.Block,
                        IsDrawn = m.IsAnkaDrawn
                    })];
                summary.DrawnNumber = summary.Entries.FirstOrDefault(e => e.IsDrawn)?.Number ?? 0;
            }

            summaries[comment.CommentID] = summary;
        }

        return summaries;
    }

    /// <inheritdoc />
    public async Task<EpisodeAnkaListDto?> GetEpisodeAnkasAsync(int episodeId, ContentViewer viewer, CancellationToken cancellationToken = default)
    {
        var episode = await context.Episodes
            .WhereReadable(viewer, timeProvider.GetUtcNow().UtcDateTime)
            .Where(e => e.EpisodeID == episodeId)
            .Select(e => new { AuthorId = e.Novel!.ProfileID })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return null;
        }

        var currentUserId = viewer.ProfileId;
        bool isAuthor = currentUserId != null && episode.AuthorId == currentUserId;

        var ankas = await context.Comments
            .Where(c => c.EpisodeID == episodeId && c.AnkaDeadline != null && !c.Block)
            .OrderBy(c => c.CommentID)
            .Select(c => new
            {
                c.CommentID,
                c.Content,
                Deadline = c.AnkaDeadline!.Value,
                IsDrawn = c.AnkaDrawnAt != null,
                Count = c.Messages!.Count(m => m.IsAnka),
                HasCurrentUserAnka = currentUserId != null && c.Messages!.Any(m => m.IsAnka && m.ProfileID == currentUserId)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var latestAuthorCommentId = await context.Comments
            .Where(c => c.EpisodeID == episodeId && c.ProfileID == episode.AuthorId && !c.Block)
            .MaxAsync(c => (int?)c.CommentID, cancellationToken);

        var now = Now;
        return new EpisodeAnkaListDto
        {
            Ankas = [.. ankas.Select(a => new EpisodeAnkaDto
            {
                CommentId = a.CommentID,
                Preview = a.Content.ToPlainTextPreview(EpisodeAnkaPreviewLength),
                IsOpen = a.Deadline > now,
                IsDrawn = a.IsDrawn,
                RemainingMilliseconds = CountdownHelper.GetRemainingMilliseconds(a.Deadline, now),
                Count = a.Count,
                HasCurrentUserAnka = currentUserId == null || isAuthor ? null : a.HasCurrentUserAnka
            })],
            LatestAuthorCommentId = latestAuthorCommentId
        };
    }

    /// <summary>
    /// 鎖住留言並重新讀取。要在交易裡呼叫：等鎖的期間安價可能已經延長、截止或抽選，狀態要在鎖住之後才檢查
    /// </summary>
    /// <param name="comment">追蹤中的留言</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>鎖住了留言時為 true；留言剛剛被刪除時為 false</returns>
    private async Task<bool> LockAndReloadAsync(Comment comment, CancellationToken cancellationToken)
    {
        if (!await context.LockCommentAsync(comment.CommentID, cancellationToken))
        {
            return false;
        }

        await context.Entry(comment).ReloadAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// 確認留言存在、在章節上，而且是作品作者自己的留言
    /// </summary>
    /// <param name="comment">留言；找不到時為 null</param>
    /// <param name="userId">目前的使用者</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task<AnkaResult> CheckAuthorAsync(Comment? comment, string userId, CancellationToken cancellationToken)
    {
        if (comment == null)
        {
            return new AnkaResult(AnkaOutcome.NotFound);
        }

        if (comment.EpisodeID is not int episodeId)
        {
            return new AnkaResult(AnkaOutcome.Invalid, "只有章節的留言可以開放安價。");
        }

        if (comment.ProfileID != userId || !await IsEpisodeAuthorAsync(episodeId, userId, cancellationToken))
        {
            return new AnkaResult(AnkaOutcome.Forbidden, "只有作者能在自己的留言開放安價。");
        }

        var isInteractable = await context.Comments
            .WhereInteractable(userId, timeProvider.GetUtcNow().UtcDateTime)
            .AnyAsync(c => c.CommentID == comment.CommentID, cancellationToken);

        return isInteractable
            ? AnkaResult.Ok
            : new AnkaResult(AnkaOutcome.Invalid, "這則評論或所在的作品目前不公開，不能操作安價。");
    }
}
