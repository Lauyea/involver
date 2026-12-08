using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.Dashboard;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 比例類指標的分子與分母。分開保存，才能重算與合併不同期間
    /// </summary>
    /// <param name="Numerator">分子</param>
    /// <param name="Denominator">分母</param>
    public readonly record struct MetricRatio(int Numerator, int Denominator)
    {
        /// <summary>
        /// 百分比（四捨五入到小數一位）；分母為 0 時無法計算，回傳 null
        /// </summary>
        public decimal? Percent => Denominator == 0 ? null : Math.Round(Numerator * 100m / Denominator, 1);
    }

    /// <summary>
    /// 一次完成的互動循環：投票結束後，同作品發布了依這次投票寫成的下一集
    /// </summary>
    /// <param name="VotingId">投票 ID</param>
    /// <param name="NextEpisodeId">下一集的章節 ID</param>
    /// <param name="NextPublishedAt">下一集的發布時間（UTC）</param>
    /// <param name="AuthorId">下一集作品的作者 ProfileID</param>
    /// <param name="VoterIds">投了這次投票的會員（不含撤銷的票）</param>
    public sealed record CompletedLoop(
        int VotingId,
        int NextEpisodeId,
        DateTime NextPublishedAt,
        string AuthorId,
        IReadOnlyCollection<string> VoterIds);

    /// <summary>
    /// 截至某個時間點的飛輪指標。每日快照與後台總覽的即時數字共用同一套期間定義
    /// </summary>
    /// <param name="CompletedLoops">近 7 天完成的互動循環數（北極星）</param>
    /// <param name="ReadToVote">近 7 天閱讀到投票的比例</param>
    /// <param name="ReturnAfterVote">投票後回訪率（下一集在 8～14 天前發布的循環）</param>
    /// <param name="VotingEpisodes">近 7 天發布的章節中附投票的比例</param>
    /// <param name="ReaderToCreators">近 30 天第一次建立作品的會員中，之前有閱讀或投票紀錄的人</param>
    /// <param name="Sharing">近 7 天的分享次數與分享帶進的讀者（Issue #298）</param>
    public sealed record FlywheelSnapshot(
        int CompletedLoops,
        MetricRatio ReadToVote,
        MetricRatio ReturnAfterVote,
        MetricRatio VotingEpisodes,
        MetricRatio ReaderToCreators,
        ShareCounts Sharing)
    {
        /// <summary>
        /// 計算截至指定時間點的飛輪指標
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcEnd">期間終點（不含，UTC）</param>
        /// <param name="localEnd">同一個時間點的伺服器時間</param>
        /// <param name="timeZone">伺服器時區</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>飛輪指標</returns>
        public static async Task<FlywheelSnapshot> CalculateAsync(
            ApplicationDbContext context,
            DateTime utcEnd,
            DateTime localEnd,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var weekStartUtc = utcEnd.AddDays(-DashboardMetrics.WeeklyDays);
            var cohortEndUtc = utcEnd.AddDays(-DashboardMetrics.ReturnDays);

            var loops = await DashboardMetrics.GetCompletedLoopsAsync(context, weekStartUtc, utcEnd, timeZone, cancellationToken);
            var readToVote = await DashboardMetrics.CountReadToVoteAsync(
                context, localEnd.AddDays(-DashboardMetrics.WeeklyDays), localEnd, timeZone, cancellationToken);
            var returnAfterVote = await DashboardMetrics.CountReturnAfterVoteAsync(
                context, cohortEndUtc.AddDays(-DashboardMetrics.WeeklyDays), cohortEndUtc, timeZone, cancellationToken);
            var votingEpisodes = await DashboardMetrics.CountVotingEpisodesAsync(context, weekStartUtc, utcEnd, cancellationToken);
            var readerToCreators = await DashboardMetrics.CountReaderToCreatorsAsync(
                context, localEnd.AddDays(-DashboardMetrics.MonthlyDays), localEnd, timeZone, cancellationToken);

            var sharing = await DashboardMetrics.CountSharesAsync(context, weekStartUtc, utcEnd, cancellationToken);

            return new FlywheelSnapshot(loops.Count, readToVote, returnAfterVote, votingEpisodes, readerToCreators, sharing);
        }

        /// <summary>
        /// 從每日快照還原飛輪指標，和即時數字比較用
        /// </summary>
        /// <param name="stat">每日快照</param>
        /// <returns>飛輪指標</returns>
        public static FlywheelSnapshot FromStat(DailySiteStat stat) => new(
            stat.WeeklyCompletedLoops,
            new MetricRatio(stat.WeeklyVotingEndReadersVoted, stat.WeeklyVotingEndReaders),
            new MetricRatio(stat.ReturnCohortVotersRead, stat.ReturnCohortVoters),
            new MetricRatio(stat.WeeklyPublishedEpisodesWithVoting, stat.WeeklyPublishedEpisodes),
            new MetricRatio(stat.MonthlyNewCreatorsFromReaders, stat.MonthlyNewCreators),
            new ShareCounts(stat.WeeklyShares, stat.WeeklyShareVisitors, stat.WeeklyShareVisitorsAnonymous));
    }

    /// <summary>
    /// Issue #294：飛輪指標。核心圈是「章節＋投票 → 讀者閱讀 → 參與 → 作者依結果寫下一集 → 讀者回來看結果」。
    /// 時間的單位：章節發布、投票結束、投票時間是 UTC；閱讀紀錄、作品建立時間與投票期限是伺服器時間，比較前用 <c>timeZone</c> 換算成 UTC。
    /// 投票的 <c>End</c>／<c>EndedAt</c> 要等有人打開章節頁才會寫入，所以指標改用 <see cref="GetVotingEndsAsync"/> 算出的實際結束時間。
    /// 查詢只取需要的欄位，在記憶體比對，SQL Server 與測試用的 SQLite 結果一致。
    /// </summary>
    public static partial class DashboardMetrics
    {
        /// <summary>
        /// 投票後回訪的觀察天數：下一集發布後這麼多天內讀了才算回訪
        /// </summary>
        public const int ReturnDays = 7;

        /// <summary>
        /// 期間內完成的互動循環。下一集的發布時間落在期間內，而且符合以下條件才算一次（每個下一集最多算一次）：
        /// <list type="bullet">
        /// <item>下一集有標記依哪次投票寫成（<c>BasedOnVotingID</c>）時用標記；沒有標記時，用同作品上一集（已發布、未刪除）的投票推斷</item>
        /// <item>投票在下一集發布時已經結束（結束時間見 <see cref="GetVotingEndsAsync"/>），而且至少有一張沒被撤銷的票</item>
        /// <item>投票與下一集屬於同一部作品</item>
        /// </list>
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcStart">下一集發布時間的起點（含，UTC）</param>
        /// <param name="utcEnd">下一集發布時間的終點（不含，UTC）</param>
        /// <param name="timeZone">伺服器時區，用來換算投票期限</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>完成的循環</returns>
        public static async Task<List<CompletedLoop>> GetCompletedLoopsAsync(
            ApplicationDbContext context,
            DateTime utcStart,
            DateTime utcEnd,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var published = await context.Episodes
                .Where(e => !e.IsDeleted && e.PublishAt >= utcStart && e.PublishAt < utcEnd)
                .Select(e => new { e.EpisodeID, e.NovelID, PublishAt = e.PublishAt!.Value, e.BasedOnVotingID, AuthorId = e.Novel!.ProfileID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (published.Count == 0)
            {
                return [];
            }

            // 沒有標記的下一集，找同作品在它之前、已經發布的上一集
            var unmarkedNovelIds = published.Where(e => e.BasedOnVotingID == null).Select(e => e.NovelID).Distinct().ToList();
            var siblings = unmarkedNovelIds.Count == 0
                ? []
                : await context.Episodes
                    .Where(e => !e.IsDeleted && unmarkedNovelIds.Contains(e.NovelID))
                    .Select(e => new { e.EpisodeID, e.NovelID, e.PublishAt })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken);

            var previousEpisodeIds = new Dictionary<int, int>();
            foreach (var next in published.Where(e => e.BasedOnVotingID == null))
            {
                var previous = siblings
                    .Where(s => s.NovelID == next.NovelID
                        && s.EpisodeID < next.EpisodeID
                        && (s.PublishAt == null || s.PublishAt <= next.PublishAt))
                    .OrderByDescending(s => s.EpisodeID)
                    .FirstOrDefault();
                if (previous != null)
                {
                    previousEpisodeIds[next.EpisodeID] = previous.EpisodeID;
                }
            }

            var markedVotingIds = published.Where(e => e.BasedOnVotingID != null).Select(e => e.BasedOnVotingID!.Value).Distinct().ToList();
            var candidateEpisodeIds = previousEpisodeIds.Values.Distinct().ToList();
            var votings = await context.Votings
                .Where(v => markedVotingIds.Contains(v.VotingID) || candidateEpisodeIds.Contains(v.EpisodeID))
                .Select(v => new { v.VotingID, v.EpisodeID, v.Episode!.NovelID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var votingIds = votings.Select(v => v.VotingID).ToList();
            var voters = await LoadVotersAsync(context, votingIds, cancellationToken);
            var ends = await GetVotingEndsAsync(context, votingIds, timeZone, cancellationToken);

            var loops = new List<CompletedLoop>();
            foreach (var next in published.OrderBy(e => e.PublishAt).ThenBy(e => e.EpisodeID))
            {
                var candidates = next.BasedOnVotingID is { } markedId
                    ? votings.Where(v => v.VotingID == markedId)
                    : previousEpisodeIds.TryGetValue(next.EpisodeID, out var previousId)
                        ? votings.Where(v => v.EpisodeID == previousId)
                        : [];

                // 結束時間不明（null）的舊投票無法判斷先後，不算
                var voting = candidates
                    .Where(v => v.NovelID == next.NovelID
                        && ends[v.VotingID] <= next.PublishAt
                        && voters.ContainsKey(v.VotingID))
                    .OrderByDescending(v => ends[v.VotingID])
                    .FirstOrDefault();
                if (voting != null)
                {
                    loops.Add(new CompletedLoop(voting.VotingID, next.EpisodeID, next.PublishAt, next.AuthorId, voters[voting.VotingID]));
                }
            }

            return loops;
        }

        /// <summary>
        /// 閱讀到投票的比例。期間內讀到結尾、而且讀到時章節還有進行中投票的會員（每人每章算一次，作者本人不算）為分母，
        /// 其中投了那一章任何一場投票的人為分子
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="localStart">讀到結尾時間的起點（含，伺服器時間）</param>
        /// <param name="localEnd">讀到結尾時間的終點（不含，伺服器時間）</param>
        /// <param name="timeZone">伺服器時區</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>分子與分母</returns>
        public static async Task<MetricRatio> CountReadToVoteAsync(
            ApplicationDbContext context,
            DateTime localStart,
            DateTime localEnd,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var reads = await context.EpisodeReads
                .Where(r => r.ReachedEnd
                    && r.ReachedEndAt >= localStart
                    && r.ReachedEndAt < localEnd
                    && r.Episode!.Votings!.Any())
                .Select(r => new { r.ProfileId, r.EpisodeId, ReachedEndAt = r.ReachedEndAt!.Value, AuthorId = r.Episode!.Novel!.ProfileID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            reads = reads.Where(r => r.ProfileId != r.AuthorId).ToList();
            if (reads.Count == 0)
            {
                return new MetricRatio(0, 0);
            }

            var episodeIds = reads.Select(r => r.EpisodeId).Distinct().ToList();
            var votings = await context.Votings
                .Where(v => episodeIds.Contains(v.EpisodeID))
                .Select(v => new { v.VotingID, v.EpisodeID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var votingIds = votings.Select(v => v.VotingID).ToList();
            var voters = await LoadVotersAsync(context, votingIds, cancellationToken);
            var ends = await GetVotingEndsAsync(context, votingIds, timeZone, cancellationToken);

            var denominator = 0;
            var numerator = 0;
            foreach (var read in reads)
            {
                var readAtUtc = ToUtc(read.ReachedEndAt, timeZone);
                // 讀到時還開著的投票：結束時間晚於讀到結尾的時間（結束時間不明的舊投票視為早就結束）
                var open = votings
                    .Where(v => v.EpisodeID == read.EpisodeId && ends[v.VotingID] > readAtUtc)
                    .ToList();
                if (open.Count == 0)
                {
                    continue;
                }

                denominator++;
                if (open.Any(v => voters.TryGetValue(v.VotingID, out var ids) && ids.Contains(read.ProfileId)))
                {
                    numerator++;
                }
            }

            return new MetricRatio(numerator, denominator);
        }

        /// <summary>
        /// 投票後回訪率。下一集發布在期間內的互動循環中，投過票的會員（每人每個循環算一次，作者本人不算）為分母，
        /// 其中在下一集發布後 <see cref="ReturnDays"/> 天內讀了下一集的人為分子。
        /// 期間要取已經滿 <see cref="ReturnDays"/> 天的範圍，回訪才有完整的觀察時間
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcStart">下一集發布時間的起點（含，UTC）</param>
        /// <param name="utcEnd">下一集發布時間的終點（不含，UTC）</param>
        /// <param name="timeZone">伺服器時區</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>分子與分母</returns>
        public static async Task<MetricRatio> CountReturnAfterVoteAsync(
            ApplicationDbContext context,
            DateTime utcStart,
            DateTime utcEnd,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var loops = await GetCompletedLoopsAsync(context, utcStart, utcEnd, timeZone, cancellationToken);
            var pairs = loops
                .SelectMany(l => l.VoterIds.Where(id => id != l.AuthorId).Select(id => (Loop: l, VoterId: id)))
                .ToList();
            if (pairs.Count == 0)
            {
                return new MetricRatio(0, 0);
            }

            var episodeIds = loops.Select(l => l.NextEpisodeId).Distinct().ToList();
            var voterIds = pairs.Select(p => p.VoterId).Distinct().ToList();
            var reads = await context.EpisodeReads
                .Where(r => episodeIds.Contains(r.EpisodeId) && voterIds.Contains(r.ProfileId))
                .Select(r => new { r.ProfileId, r.EpisodeId, r.FirstReadAt })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var firstReads = reads.ToDictionary(r => (r.ProfileId, r.EpisodeId), r => ToUtc(r.FirstReadAt, timeZone));

            var returned = pairs.Count(p =>
                firstReads.TryGetValue((p.VoterId, p.Loop.NextEpisodeId), out var readAt)
                && readAt <= p.Loop.NextPublishedAt.AddDays(ReturnDays));

            return new MetricRatio(returned, pairs.Count);
        }

        /// <summary>
        /// 附投票的章節比例。期間內發布、未刪除的章節為分母，其中有建立投票的章節為分子
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcStart">發布時間的起點（含，UTC）</param>
        /// <param name="utcEnd">發布時間的終點（不含，UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>分子與分母</returns>
        public static async Task<MetricRatio> CountVotingEpisodesAsync(
            ApplicationDbContext context,
            DateTime utcStart,
            DateTime utcEnd,
            CancellationToken cancellationToken = default)
        {
            var episodes = context.Episodes
                .Where(e => !e.IsDeleted && e.PublishAt >= utcStart && e.PublishAt < utcEnd);

            var total = await episodes.CountAsync(cancellationToken);
            var withVoting = await episodes.CountAsync(e => e.Votings!.Any(), cancellationToken);
            return new MetricRatio(withVoting, total);
        }

        /// <summary>
        /// 讀者轉作者。第一次建立作品（含之後刪除的作品）的時間落在期間內的會員為分母，
        /// 其中在建立第一部作品之前有閱讀紀錄或投過票的人為分子
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="localStart">起始時間（含，伺服器時間）</param>
        /// <param name="localEnd">結束時間（不含，伺服器時間）</param>
        /// <param name="timeZone">伺服器時區</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>分子（讀者轉作者人數）與分母（新作者人數）</returns>
        public static async Task<MetricRatio> CountReaderToCreatorsAsync(
            ApplicationDbContext context,
            DateTime localStart,
            DateTime localEnd,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            var newCreators = await context.Novels
                .GroupBy(n => n.ProfileID)
                .Select(g => new { ProfileId = g.Key, FirstCreatedAt = g.Min(n => n.CreateTime) })
                .Where(x => x.FirstCreatedAt >= localStart && x.FirstCreatedAt < localEnd)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (newCreators.Count == 0)
            {
                return new MetricRatio(0, 0);
            }

            var creatorIds = newCreators.Select(c => c.ProfileId).ToList();
            var firstReads = await context.EpisodeReads
                .Where(r => creatorIds.Contains(r.ProfileId))
                .GroupBy(r => r.ProfileId)
                .Select(g => new { ProfileId = g.Key, FirstReadAt = g.Min(r => r.FirstReadAt) })
                .AsNoTracking()
                .ToDictionaryAsync(x => x.ProfileId, x => x.FirstReadAt, cancellationToken);
            // 投票時間是 UTC；開始記錄時間之前的舊票沒有時間，一定早於期間
            var votes = await context.Votes
                .Where(v => v.OwnerID != null && creatorIds.Contains(v.OwnerID) && v.RevokedAt == null)
                .Select(v => new { OwnerID = v.OwnerID!, v.CreatedAt })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var fromReaders = newCreators.Count(c =>
                (firstReads.TryGetValue(c.ProfileId, out var readAt) && readAt < c.FirstCreatedAt)
                || votes.Any(v => v.OwnerID == c.ProfileId
                    && (v.CreatedAt == null || v.CreatedAt < ToUtc(c.FirstCreatedAt, timeZone))));

            return new MetricRatio(fromReaders, newCreators.Count);
        }

        /// <summary>
        /// 每場投票實際的結束時間（UTC）。<c>End</c>／<c>EndedAt</c> 要等有人打開章節頁才會寫入，不能直接拿來比較先後：
        /// <list type="bullet">
        /// <item>限時投票：期限一到就結束，用期限換算成 UTC，不管有沒有人打開過頁面</item>
        /// <item>限量、限值投票：已結束時，用最後一張票的時間（達到上限的那一票）；沒有投票時間的舊資料退回 <c>EndedAt</c></item>
        /// <item>還沒結束的投票是 <see cref="DateTime.MaxValue"/>；已結束但時間不明的舊投票是 null</item>
        /// </list>
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="votingIds">投票 ID</param>
        /// <param name="timeZone">伺服器時區，用來換算投票期限</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>每場投票的結束時間</returns>
        public static async Task<Dictionary<int, DateTime?>> GetVotingEndsAsync(
            ApplicationDbContext context,
            List<int> votingIds,
            TimeZoneInfo timeZone,
            CancellationToken cancellationToken = default)
        {
            if (votingIds.Count == 0)
            {
                return [];
            }

            var votings = await context.Votings
                .Where(v => votingIds.Contains(v.VotingID))
                .Select(v => new { v.VotingID, v.Limit, v.DeadLine, v.End, v.EndedAt })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var endedByCount = votings
                .Where(v => v.End && !(v.Limit == LimitType.Time && v.DeadLine != null))
                .Select(v => v.VotingID)
                .ToList();
            // 撤銷的票也算：撤銷不會讓已結束的投票重新開放
            var lastVotes = endedByCount.Count == 0
                ? []
                : (await context.Votes
                    .Where(v => v.CreatedAt != null
                        && v.NormalOptionID != null
                        && endedByCount.Contains(v.NormalOption!.VotingID))
                    .Select(v => new { v.NormalOption!.VotingID, CreatedAt = v.CreatedAt!.Value })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                    .GroupBy(v => v.VotingID)
                    .ToDictionary(g => g.Key, g => g.Max(v => v.CreatedAt));

            return votings.ToDictionary(v => v.VotingID, DateTime? (v) =>
            {
                if (v.Limit == LimitType.Time && v.DeadLine is { } deadLine)
                {
                    return ToUtc(deadLine, timeZone);
                }

                if (!v.End)
                {
                    return DateTime.MaxValue;
                }

                return lastVotes.TryGetValue(v.VotingID, out var lastVoteAt) ? lastVoteAt : v.EndedAt;
            });
        }

        /// <summary>
        /// 每場投票的投票者（不含撤銷的票）；沒有人投的投票不會出現在結果裡
        /// </summary>
        private static async Task<Dictionary<int, IReadOnlyCollection<string>>> LoadVotersAsync(
            ApplicationDbContext context,
            List<int> votingIds,
            CancellationToken cancellationToken)
        {
            if (votingIds.Count == 0)
            {
                return [];
            }

            var rows = await context.Votes
                .Where(v => v.RevokedAt == null
                    && v.OwnerID != null
                    && v.NormalOptionID != null
                    && votingIds.Contains(v.NormalOption!.VotingID))
                .Select(v => new { v.NormalOption!.VotingID, OwnerID = v.OwnerID! })
                .Distinct()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return rows
                .GroupBy(r => r.VotingID)
                .ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.Select(r => r.OwnerID).ToHashSet());
        }

        /// <summary>
        /// 把伺服器時間換算成 UTC
        /// </summary>
        private static DateTime ToUtc(DateTime serverLocal, TimeZoneInfo timeZone)
            => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(serverLocal, DateTimeKind.Unspecified), timeZone);
    }
}
