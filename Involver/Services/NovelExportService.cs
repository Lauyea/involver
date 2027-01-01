#nullable enable

using System.Linq.Expressions;
using System.Text;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Helpers;

using Microsoft.EntityFrameworkCore;

using ReverseMarkdown;

namespace Involver.Services;

/// <summary>
/// 把整部作品匯出成一個 Markdown 檔（Issue #396），給作者保存跑團紀錄，或改寫成另一部作品
/// </summary>
public interface INovelExportService
{
    /// <summary>
    /// 匯出作品的介紹、已發布的章節，以及所有人的評論、擲骰、投票、安價與回覆。
    /// 內容包含其他會員的評論，只能給作者本人；權限由呼叫端先檢查
    /// </summary>
    /// <param name="novel">要匯出的作品</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>Markdown</returns>
    Task<string> ExportAsync(Novel novel, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="ankaService">安價狀態</param>
/// <param name="votingEndService">結束已到期的投票</param>
/// <param name="timeProvider">目前時間</param>
public class NovelExportService(
    ApplicationDbContext context,
    IAnkaService ankaService,
    VotingEndService votingEndService,
    TimeProvider timeProvider) : INovelExportService
{
    /// <inheritdoc />
    public async Task<string> ExportAsync(Novel novel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(novel);

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // 剛到期、排程還沒結束的投票先結束，匯出的才是結果而不是「投票中」
        await votingEndService.EndDueInNovelAsync(novel.NovelID, nowUtc, cancellationToken);

        var converter = new Converter();
        var sb = new StringBuilder();
        sb.AppendLine($"# {MarkdownExportHelper.FromPlainText(converter, novel.Title)}");
        sb.AppendLine();
        AppendContent(sb, MarkdownExportHelper.FromStoredContent(converter, novel.Introduction));

        var episodeIds = await context.Episodes
            .Where(e => e.NovelID == novel.NovelID && !e.IsDeleted)
            .WherePublished(nowUtc)
            .OrderBy(e => e.EpisodeID)
            .Select(e => e.EpisodeID)
            .ToListAsync(cancellationToken);

        // 一次只讀一章，長篇作品不會把全文和所有評論同時放進記憶體
        foreach (var episodeId in episodeIds)
        {
            await AppendEpisodeAsync(sb, converter, episodeId, cancellationToken);
        }

        await AppendCommentsAsync(sb, converter, c => c.NovelID == novel.NovelID, [], "## 作品頁的評論", commentLevel: 3, cancellationToken);

        return sb.ToString();
    }

    /// <summary>
    /// 輸出一章：標題、正文、章節投票與評論
    /// </summary>
    /// <param name="sb">輸出的位置</param>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task AppendEpisodeAsync(StringBuilder sb, Converter converter, int episodeId, CancellationToken cancellationToken)
    {
        var episode = await context.Episodes
            .Where(e => e.EpisodeID == episodeId)
            .Select(e => new { e.Title, e.Content })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return;
        }

        sb.AppendLine($"## {MarkdownExportHelper.FromPlainText(converter, episode.Title)}");
        sb.AppendLine();
        AppendContent(sb, MarkdownExportHelper.FromStoredContent(converter, episode.Content));

        var votings = await context.Votings
            .Where(v => v.EpisodeID == episodeId)
            .SelectExport()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 章節投票在正文後面，評論投票跟著所在的評論（Issue #426），和頁面的順序一致
        var episodeVotings = votings.Where(v => v.Voting.CommentID == null).ToList();
        if (episodeVotings.Count != 0)
        {
            sb.AppendLine("### 投票");
            sb.AppendLine();
            foreach (var item in episodeVotings)
            {
                AppendContent(sb, MarkdownExportHelper.FormatVoting(converter, item.Voting, item.Options));
            }
        }

        await AppendCommentsAsync(sb, converter, c => c.EpisodeID == episodeId, votings, "### 評論", commentLevel: 4, cancellationToken);
    }

    /// <summary>
    /// 輸出一個評論區的所有評論，每則以名稱為標題；沒有評論時不輸出
    /// </summary>
    /// <param name="sb">輸出的位置</param>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="filter">哪一個評論區</param>
    /// <param name="votings">這個評論區所在章節的投票</param>
    /// <param name="heading">評論區的標題，包含 #</param>
    /// <param name="commentLevel">每則評論的標題層級，底下的投票、安價與回覆再低一級</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task AppendCommentsAsync(
        StringBuilder sb,
        Converter converter,
        Expression<Func<Comment, bool>> filter,
        IReadOnlyCollection<VotingExport> votings,
        string heading,
        int commentLevel,
        CancellationToken cancellationToken)
    {
        var comments = await context.Comments
            .Where(filter)
            .Include(c => c.Profile)
            .Include(c => c.Dices)
            .OrderBy(c => c.CommentID)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (comments.Count == 0)
        {
            return;
        }

        // 依發表的順序：用更新時間排的話，編輯過的回覆會跑到後面
        var commentIds = comments.Select(c => c.CommentID).ToList();
        var messages = (await context.Messages
            .Where(m => commentIds.Contains(m.CommentID))
            .Include(m => m.Profile)
            .OrderBy(m => m.MessageID)
            .AsNoTracking()
            .ToListAsync(cancellationToken))
            .ToLookup(m => m.CommentID);

        // 被封鎖的評論和頁面一樣不列出投票與安價；底下的安價當成一般回覆列出
        var ankas = await ankaService.GetSummariesAsync([.. comments.Where(c => !c.Block)], currentUserId: null, cancellationToken);

        sb.AppendLine(heading);
        sb.AppendLine();
        foreach (var comment in comments)
        {
            sb.AppendLine($"{new string('#', commentLevel)} {MarkdownExportHelper.FormatUserName(converter, comment.Profile)}");
            sb.AppendLine();
            AppendContent(sb, MarkdownExportHelper.FormatComment(converter, comment));
            MarkdownExportHelper.AppendCommentDetails(
                sb,
                converter,
                commentLevel + 1,
                comment.Block ? null : votings.FirstOrDefault(v => v.Voting.CommentID == comment.CommentID),
                ankas.GetValueOrDefault(comment.CommentID),
                [.. messages[comment.CommentID]]);
        }
    }

    /// <summary>
    /// 輸出一段內容，後面空一行；沒有內容時不輸出
    /// </summary>
    /// <param name="sb">輸出的位置</param>
    /// <param name="markdown">Markdown</param>
    private static void AppendContent(StringBuilder sb, string markdown)
    {
        if (markdown.Length == 0)
        {
            return;
        }

        sb.AppendLine(markdown);
        sb.AppendLine();
    }
}
