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
    /// <param name="BasedOnVotingId">作者標記的依據投票；沒有標記時為 null</param>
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
    /// <item>章節有標記依哪次投票寫成（<c>BasedOnVotingID</c>）時用標記；沒有標記時，用同作品上一集（已發布、未刪除）的投票推斷</item>
    /// <item>投票在章節發布時已經結束（結束時間見 <see cref="DashboardMetrics.GetVotingEndsAsync"/>），而且至少有一張沒被撤銷的票</item>
    /// <item>投票與章節屬於同一部作品</item>
    /// </list>
    /// 符合的投票有好幾場時（上一集有多場投票），取最晚結束的一場。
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
        /// <returns>章節 ID 對應依據的投票；找不到的章節不會出現在結果裡</returns>
        public static async Task<Dictionary<int, BasisVoting>> FindAsync(
            ApplicationDbContext context,
            IReadOnlyCollection<BasisEpisode> episodes,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            if (episodes.Count == 0)
            {
                return [];
            }

            // 沒有標記的章節，找同作品在它之前、已經發布的上一集
            var unmarkedNovelIds = episodes.Where(e => e.BasedOnVotingId == null).Select(e => e.NovelId).Distinct().ToList();
            var siblings = unmarkedNovelIds.Count == 0
                ? []
                : await context.Episodes
                    .Where(e => !e.IsDeleted && unmarkedNovelIds.Contains(e.NovelID))
                    .Select(e => new { e.EpisodeID, e.NovelID, e.PublishAt })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken);

            // 「上一集」的規則和作者標記的預設值共用（EpisodeVotingLink.FindPreviousEpisodeId）
            var siblingsByNovel = siblings
                .GroupBy(s => s.NovelID)
                .ToDictionary(g => g.Key, g => g.Select(s => (s.EpisodeID, s.PublishAt)).ToList());
            var previousEpisodeIds = new Dictionary<int, int>();
            foreach (var next in episodes.Where(e => e.BasedOnVotingId == null))
            {
                var previousId = EpisodeVotingLink.FindPreviousEpisodeId(
                    siblingsByNovel.GetValueOrDefault(next.NovelId, []),
                    next.EpisodeId,
                    next.PublishAt);
                if (previousId != null)
                {
                    previousEpisodeIds[next.EpisodeId] = previousId.Value;
                }
            }

            var markedVotingIds = episodes.Where(e => e.BasedOnVotingId != null).Select(e => e.BasedOnVotingId!.Value).Distinct().ToList();
            var candidateEpisodeIds = previousEpisodeIds.Values.Distinct().ToList();
            var votings = await context.Votings
                .Where(v => markedVotingIds.Contains(v.VotingID) || candidateEpisodeIds.Contains(v.EpisodeID))
                .Select(v => new { v.VotingID, v.EpisodeID, v.Episode!.NovelID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var votingIds = votings.Select(v => v.VotingID).ToList();
            var voters = await DashboardMetrics.LoadVotersAsync(context, votingIds, cancellationToken);
            var ends = await DashboardMetrics.GetVotingEndsAsync(context, votingIds, timeZone, cancellationToken);

            var result = new Dictionary<int, BasisVoting>();
            foreach (var next in episodes)
            {
                var candidates = next.BasedOnVotingId is { } markedId
                    ? votings.Where(v => v.VotingID == markedId)
                    : previousEpisodeIds.TryGetValue(next.EpisodeId, out var previousId)
                        ? votings.Where(v => v.EpisodeID == previousId)
                        : [];

                // 結束時間不明（null）的舊投票無法判斷先後，不算
                var voting = candidates
                    .Where(v => v.NovelID == next.NovelId
                        && ends[v.VotingID] <= next.PublishAt
                        && voters.ContainsKey(v.VotingID))
                    .OrderByDescending(v => ends[v.VotingID])
                    .FirstOrDefault();
                if (voting != null)
                {
                    result[next.EpisodeId] = new BasisVoting(voting.VotingID, voters[voting.VotingID]);
                }
            }

            return result;
        }
    }
}
