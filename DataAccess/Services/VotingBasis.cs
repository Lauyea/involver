using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 要找出依據投票的章節
    /// </summary>
    /// <param name="EpisodeId">章節 ID</param>
    /// <param name="NovelId">作品 ID</param>
    /// <param name="PublishAt">發布時間（UTC）</param>
    /// <param name="BasedOnVotingId">作者標記的依據投票；null 代表不是依投票寫成</param>
    public sealed record BasisEpisode(int EpisodeId, int NovelId, DateTime PublishAt, int? BasedOnVotingId);

    /// <summary>
    /// 章節依據的投票
    /// </summary>
    /// <param name="VotingId">投票 ID</param>
    /// <param name="VoterIds">投了這次投票的會員（不含撤銷的票）</param>
    public sealed record BasisVoting(int VotingId, IReadOnlyCollection<string> VoterIds);

    /// <summary>
    /// 找出章節是依哪次投票的結果寫成。飛輪指標（Issue #294）與新章節通知（Issue #295）共用同一套判斷：
    /// <list type="bullet">
    /// <item>只看作者的標記（<c>BasedOnVotingID</c>）。沒有標記就是不是依投票寫成，不用上一集的投票推斷：
    /// 新增與編輯章節時，只要有已經結束的投票就會詢問作者，新增時還會先選好上一集的投票，所以留空是作者的選擇，
    /// 或是寫這一集的時候投票還沒有結果</item>
    /// <item>投票在章節發布時已經結束（結束時間見 <see cref="DashboardMetrics.GetVotingEndsAsync"/>），而且至少有一張沒被撤銷的票</item>
    /// <item>投票與章節屬於同一部作品</item>
    /// </list>
    /// </summary>
    public static class VotingBasis
    {
        /// <summary>
        /// 找出每個章節依據的投票
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="episodes">章節</param>
        /// <param name="timeZone">伺服器時區，用來換算投票期限</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>章節 ID 對應依據的投票；不是依投票寫成的章節不會出現在結果裡</returns>
        public static async Task<Dictionary<int, BasisVoting>> FindAsync(
            ApplicationDbContext context,
            IReadOnlyCollection<BasisEpisode> episodes,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var markedVotingIds = episodes
                .Where(e => e.BasedOnVotingId != null)
                .Select(e => e.BasedOnVotingId!.Value)
                .Distinct()
                .ToList();
            if (markedVotingIds.Count == 0)
            {
                return [];
            }

            var novelIds = await context.Votings
                .Where(v => markedVotingIds.Contains(v.VotingID))
                .Select(v => new { v.VotingID, v.Episode!.NovelID })
                .AsNoTracking()
                .ToDictionaryAsync(v => v.VotingID, v => v.NovelID, cancellationToken);
            var voters = await DashboardMetrics.LoadVotersAsync(context, markedVotingIds, cancellationToken);
            var ends = await DashboardMetrics.GetVotingEndsAsync(context, markedVotingIds, timeZone, cancellationToken);

            var result = new Dictionary<int, BasisVoting>();
            foreach (var episode in episodes)
            {
                // 結束時間不明（null）的舊投票無法判斷先後，不算
                if (episode.BasedOnVotingId is { } votingId
                    && novelIds.TryGetValue(votingId, out var novelId)
                    && novelId == episode.NovelId
                    && ends[votingId] <= episode.PublishAt
                    && voters.TryGetValue(votingId, out var voterIds))
                {
                    result[episode.EpisodeId] = new BasisVoting(votingId, voterIds);
                }
            }

            return result;
        }
    }
}
