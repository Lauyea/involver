using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 章節依哪次投票的結果寫成（<see cref="Models.NovelModel.Episode.BasedOnVotingID"/>，Issue #301 拆出的作者標記）。
    /// 作者可以選的投票、新增章節時的預設值（同作品上一集的投票），以及伺服器端的驗證都放在這裡。
    /// 「上一集」的規則（同作品、ID 較小、發布時間不晚於這一集、未刪除，取 ID 最大）由 <see cref="FindPreviousEpisodeId"/> 提供。
    /// 飛輪指標與新章節通知（<see cref="VotingBasis"/>）只看作者選的結果，不另外推斷
    /// </summary>
    public static class EpisodeVotingLink
    {
        /// <summary>
        /// 作者可以選的一場投票
        /// </summary>
        /// <param name="VotingId">投票 ID</param>
        /// <param name="Title">投票標題</param>
        /// <param name="EpisodeId">投票所在的章節 ID</param>
        /// <param name="EpisodeTitle">投票所在的章節標題</param>
        /// <param name="EndedAt">投票結束的時間（UTC）；#294 之前結束、又沒有期限的投票為 null</param>
        public sealed record Candidate(int VotingId, string Title, int EpisodeId, string EpisodeTitle, DateTime? EndedAt);

        /// <summary>
        /// 找出同作品的「上一集」：章節 ID 比這一集小、發布時間不晚於這一集（沒有發布時間的舊資料視為已發布）的章節中，ID 最大的一集。
        /// 呼叫端要先排除軟刪除的章節，並只傳入同一部作品的章節
        /// </summary>
        /// <param name="siblings">同作品、未刪除的章節（ID 與發布時間）</param>
        /// <param name="episodeId">這一集的 ID；新增章節還沒有 ID 時傳 null，代表所有既有的章節都在它之前</param>
        /// <param name="publishAt">這一集的發布時間（UTC）</param>
        /// <returns>上一集的 ID；沒有時為 null</returns>
        public static int? FindPreviousEpisodeId(
            IEnumerable<(int EpisodeId, DateTime? PublishAt)> siblings,
            int? episodeId,
            DateTime publishAt)
        {
            int? previousId = null;
            foreach (var sibling in siblings)
            {
                if ((episodeId == null || sibling.EpisodeId < episodeId)
                    && (sibling.PublishAt == null || sibling.PublishAt <= publishAt)
                    && (previousId == null || sibling.EpisodeId > previousId))
                {
                    previousId = sibling.EpisodeId;
                }
            }

            return previousId;
        }

        /// <summary>
        /// 列出作者可以選的投票：同一部作品、在這一集之前的章節上（章節沒有軟刪除）、已經結束的投票。
        /// 一場投票只對應一個章節（Issue #403），已經被其他未刪除的章節標記的投票不列出；所在評論被封鎖的投票也不列出（Issue #426）。
        /// 依章節由新到舊、同一章內由新到舊排序
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="novelId">作品 ID</param>
        /// <param name="episodeId">這一集的 ID；新增章節時傳 null</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>可以選的投票</returns>
        public static async Task<List<Candidate>> GetCandidatesAsync(
            ApplicationDbContext context,
            int novelId,
            int? episodeId,
            CancellationToken cancellationToken = default)
        {
            return await context.Votings
                .Where(v => v.End
                    && v.Episode!.NovelID == novelId
                    && !v.Episode.IsDeleted
                    && (episodeId == null || v.EpisodeID < episodeId)
                    && !context.Episodes.Any(e => e.BasedOnVotingID == v.VotingID && !e.IsDeleted && e.EpisodeID != episodeId))
                .WhereCommentNotBlocked()
                .OrderByDescending(v => v.EpisodeID)
                .ThenByDescending(v => v.VotingID)
                .Select(v => new Candidate(v.VotingID, v.Title, v.EpisodeID, v.Episode!.Title, v.EndedAt))
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// 新增章節時的預設值：同作品上一集（見 <see cref="FindPreviousEpisodeId"/>）已結束的投票中，最晚結束的一場。
        /// 上一集沒有已結束的投票時為 null，不往更早的章節找
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="novelId">作品 ID</param>
        /// <param name="candidates">由 <see cref="GetCandidatesAsync"/> 取得的可選投票</param>
        /// <param name="publishAt">新章節的發布時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>預設的投票 ID</returns>
        public static async Task<int?> GetDefaultVotingIdAsync(
            ApplicationDbContext context,
            int novelId,
            IReadOnlyCollection<Candidate> candidates,
            DateTime publishAt,
            CancellationToken cancellationToken = default)
        {
            if (candidates.Count == 0)
            {
                return null;
            }

            var siblings = await context.Episodes
                .Where(e => e.NovelID == novelId && !e.IsDeleted)
                .Select(e => new { e.EpisodeID, e.PublishAt })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var previousId = FindPreviousEpisodeId(siblings.Select(e => (e.EpisodeID, e.PublishAt)), null, publishAt);
            if (previousId == null)
            {
                return null;
            }

            // 結束時間不明的舊投票排在最後，同時結束時取 ID 較大的
            return candidates
                .Where(c => c.EpisodeId == previousId)
                .OrderByDescending(c => c.EndedAt ?? DateTime.MinValue)
                .ThenByDescending(c => c.VotingId)
                .Select(c => (int?)c.VotingId)
                .FirstOrDefault();
        }

        /// <summary>
        /// 驗證表單送來的投票 ID：null 代表「不是依投票寫成」；有值時必須在可選的投票裡，不能信任表單。
        /// 編輯時沿用原本的標記不算錯（例如那場投票所在的章節後來被刪除）
        /// </summary>
        /// <param name="candidates">由 <see cref="GetCandidatesAsync"/> 取得的可選投票</param>
        /// <param name="votingId">表單送來的投票 ID</param>
        /// <param name="currentVotingId">章節目前的標記；新增章節時為 null</param>
        /// <returns>投票 ID 可以使用</returns>
        public static bool IsAllowed(IReadOnlyCollection<Candidate> candidates, int? votingId, int? currentVotingId = null)
            => votingId == null
                || votingId == currentVotingId
                || candidates.Any(c => c.VotingId == votingId);
    }
}
