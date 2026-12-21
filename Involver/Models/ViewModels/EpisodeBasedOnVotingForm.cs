using System.ComponentModel.DataAnnotations;

using DataAccess.Data;
using DataAccess.Services;

using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.EntityFrameworkCore;

namespace Involver.Models.ViewModels;

/// <summary>
/// 新增／編輯章節時的「這一篇依哪次投票的結果寫成」（Issue #301 拆出的作者標記）。
/// 只有 <see cref="VotingId"/> 從表單綁定，可選的投票每次都由伺服器重新查詢
/// </summary>
public class EpisodeBasedOnVotingForm
{
    /// <summary>
    /// 選的投票 ID；null 代表不是依投票寫成
    /// </summary>
    [Display(Name = "這一篇依哪次投票的結果寫成")]
    public int? VotingId { get; set; }

    /// <summary>
    /// 可以選的投票（同作品、這一集之前、已結束），不從表單綁定
    /// </summary>
    [BindNever]
    [ValidateNever]
    public IReadOnlyList<EpisodeVotingLink.Candidate> Options { get; set; } = [];

    /// <summary>
    /// 依章節分組的可選投票，供下拉選單的 optgroup 使用
    /// </summary>
    [ValidateNever]
    public IEnumerable<IGrouping<(int EpisodeId, string EpisodeTitle), EpisodeVotingLink.Candidate>> OptionGroups
        => Options.GroupBy(o => (o.EpisodeId, o.EpisodeTitle));

    /// <summary>
    /// 查出可以選的投票。編輯時，章節原本標記的投票如果已經不在清單裡（例如投票所在的章節被刪除），
    /// 仍然加在最後，讓下拉選單顯示原本的選擇，不會在作者沒改的情況下被清除。
    /// 查詢前先結束這部作品已經到期的投票：排程每 10 分鐘才跑一次，投票剛截止就發下一章時才選得到（Issue #403）
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="votingEndService">結束到期投票的服務</param>
    /// <param name="novelId">作品 ID</param>
    /// <param name="episodeId">章節 ID；新增章節時為 null</param>
    /// <param name="currentVotingId">章節目前的標記；新增章節時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以選的投票</returns>
    public static async Task<List<EpisodeVotingLink.Candidate>> LoadOptionsAsync(
        ApplicationDbContext context,
        VotingEndService votingEndService,
        int novelId,
        int? episodeId,
        int? currentVotingId,
        CancellationToken cancellationToken)
    {
        await votingEndService.EndDueInNovelAsync(novelId, DateTime.UtcNow, cancellationToken);
        var options = await EpisodeVotingLink.GetCandidatesAsync(context, novelId, episodeId, cancellationToken);
        if (currentVotingId is { } currentId && options.All(o => o.VotingId != currentId))
        {
            var current = await context.Votings
                .Where(v => v.VotingID == currentId)
                .Select(v => new EpisodeVotingLink.Candidate(v.VotingID, v.Title, v.EpisodeID, v.Episode!.Title, v.EndedAt))
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (current != null)
            {
                options.Add(current);
            }
        }

        return options;
    }
}
