using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 一次排程處理的結果
    /// </summary>
    /// <param name="Episodes">處理完的章節數（含不發通知、只標記的）</param>
    /// <param name="Articles">處理完的文章數（含不發通知、只標記的）</param>
    /// <param name="Notifications">發出的通知數</param>
    public sealed record FollowUpdateResult(int Episodes, int Articles, int Notifications);

    /// <summary>
    /// Issue #295：新章節與新文章的站內通知。立即發布與排定發布的章節都由排程掃描發出（排定的章節到了時間就出現，沒有 request 經過）。
    /// <list type="bullet">
    /// <item>找出已發布、<c>NotifiedAt</c> 是 null 的章節與文章，處理完就寫入 <c>NotifiedAt</c>，沒有收件人也一樣</item>
    /// <item>新章節的收件人：追蹤作品的會員、追蹤作者的會員、這一集依據的投票（<see cref="VotingBasis"/>）的投票者；新文章的收件人：追蹤作者的會員。同一個人只收一則，作者自己不收</item>
    /// <item>章節發布前就標記的出場角色，發布後另外通知原創者（發布後才標記的由網站立即通知）</item>
    /// <item>同一次掃到同一位作者的多篇文章時，每位收件人只收一則合併的通知</item>
    /// <item>發布超過 <see cref="NotifyWindow"/> 才掃到的，或已刪除、被封鎖的，只寫入 <c>NotifiedAt</c>、不發通知</item>
    /// </list>
    /// <c>NotifiedAt</c> 用條件式更新寫入，和通知放在同一個交易：排程重跑或同時執行都不會重送，寫入失敗時通知也不會留下。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="timeZone">伺服器時區（正式環境是台灣時間），用來換算章節與文章的伺服器時間與通知的建立時間</param>
    public class FollowUpdateNotifier(ApplicationDbContext context, TimeZoneInfo timeZone)
    {
        /// <summary>
        /// 發布超過這麼久才掃到的作品只標記、不通知：#294 上線後到這個排程上線前累積的作品，或排程停擺很久之後，不一次發出過時的通知
        /// </summary>
        public static readonly TimeSpan NotifyWindow = TimeSpan.FromDays(3);

        /// <summary>
        /// 一次最多處理的章節數與文章數（各自計算）
        /// </summary>
        public const int BatchSize = 200;

        /// <summary>
        /// 每位作者一次最多處理的章節數與文章數（各自計算）。一位作者一次發布很多時，剩下的由之後的排程接著處理，不會排在其他作者前面
        /// </summary>
        public const int AuthorBatchSize = 20;

        /// <summary>
        /// 處理還沒通知的新章節與新文章
        /// </summary>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>處理結果</returns>
        public async Task<FollowUpdateResult> RunAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var (episodes, episodeNotifications) = await NotifyEpisodesAsync(nowUtc, cancellationToken);
            var (articles, articleNotifications) = await NotifyArticlesAsync(nowUtc, cancellationToken);
            return new FollowUpdateResult(episodes, articles, episodeNotifications + articleNotifications);
        }

        /// <summary>
        /// 新章節：追蹤作品、追蹤作者的會員與上一集的投票者
        /// </summary>
        /// <returns>處理完的章節數與發出的通知數</returns>
        private async Task<(int Processed, int Notifications)> NotifyEpisodesAsync(DateTime nowUtc, CancellationToken cancellationToken)
        {
            var pending = await context.Profiles
                .SelectMany(p => context.Episodes
                    .Where(e => e.Novel!.ProfileID == p.ProfileID && e.NotifiedAt == null && (e.PublishAt == null || e.PublishAt <= nowUtc))
                    .OrderBy(e => e.EpisodeID)
                    .Take(AuthorBatchSize))
                .OrderBy(e => e.EpisodeID)
                .Take(BatchSize)
                .Select(e => new
                {
                    e.EpisodeID,
                    e.Title,
                    e.NovelID,
                    e.PublishAt,
                    e.UpdateTime,
                    e.BasedOnVotingID,
                    Hidden = e.IsDeleted || e.Novel!.IsDeleted || e.Novel.Block,
                    NovelTitle = e.Novel!.Title,
                    AuthorId = e.Novel.ProfileID,
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (pending.Count == 0)
            {
                return (0, 0);
            }

            // #294 之前的章節沒有發布時間，用更新時間（伺服器時間）代替
            var items = pending
                .Select(e => new { Episode = e, PublishedAt = e.PublishAt ?? ToUtc(e.UpdateTime) })
                .ToList();
            var fresh = items.Where(x => !x.Episode.Hidden && x.PublishedAt >= nowUtc - NotifyWindow).ToList();

            var novelIds = fresh.Select(x => x.Episode.NovelID).Distinct().ToList();
            var authorIds = fresh.Select(x => x.Episode.AuthorId).Distinct().ToList();
            var novelFollowers = await LoadFollowersAsync(f => f.NovelID != null && novelIds.Contains(f.NovelID.Value), f => f.NovelID!.Value, cancellationToken);
            var authorFollowers = await LoadFollowersAsync(f => f.ProfileID != null && authorIds.Contains(f.ProfileID), f => f.ProfileID!, cancellationToken);
            var bases = await VotingBasis.FindAsync(
                context,
                fresh.Select(x => new BasisEpisode(x.Episode.EpisodeID, x.Episode.NovelID, x.PublishedAt, x.Episode.BasedOnVotingID)).ToList(),
                timeZone,
                cancellationToken);

            var audience = await PrivateNovelAudience.LoadAsync(context, novelIds, cancellationToken);
            var createdLocal = ToLocal(nowUtc);
            var freshIds = fresh.Select(x => x.Episode.EpisodeID).ToHashSet();
            var characters = await LoadScheduledCharactersAsync(freshIds, cancellationToken);

            // 排程的連線有重試：遇到暫時性錯誤時整個交易重做。上一次其實已經提交時，條件式更新改不到資料，不會再通知
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    DetachPendingNotifications();
                    var notifications = 0;
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    foreach (var item in items)
                    {
                        var episode = item.Episode;
                        if (!await TryMarkEpisodeAsync(episode.EpisodeID, nowUtc, token) || !freshIds.Contains(episode.EpisodeID))
                        {
                            continue;
                        }

                        var url = $"/Episodes/Details?id={episode.EpisodeID}";
                        var novelTitle = NotificationBuilder.Encode(episode.NovelTitle);
                        var sent = new HashSet<string> { episode.AuthorId };

                        // 私人房間只通知成員：追蹤作者的人與離開的成員看不到（Issue #396）
                        bool CanReceive(string profileId) => audience.Includes(episode.NovelID, profileId);

                        // 投票者優先：收到的是「依投票結果寫成」，不是一般的新章節通知
                        if (bases.TryGetValue(episode.EpisodeID, out var basis))
                        {
                            foreach (var voterId in basis.VoterIds.Where(CanReceive).Where(sent.Add))
                            {
                                context.Notifications.Add(NotificationBuilder.Create(
                                    voterId, NotificationType.NewEpisode, $"依你參與的投票結果，寫成了《{novelTitle}》的下一集", episode.Title, url, episode.AuthorId, createdLocal));
                                notifications++;
                            }
                        }

                        var followers = novelFollowers.GetValueOrDefault(episode.NovelID, [])
                            .Concat(authorFollowers.GetValueOrDefault(episode.AuthorId, []));
                        foreach (var followerId in followers.Where(CanReceive).Where(sent.Add))
                        {
                            context.Notifications.Add(NotificationBuilder.Create(
                                followerId, NotificationType.NewEpisode, $"發布了《{novelTitle}》的新章節", episode.Title, url, episode.AuthorId, createdLocal));
                            notifications++;
                        }

                        // 原創角色出場是另一件事，追蹤者同時是原創者時兩則都收。文字和網站端的 NotificationSetter.ForCharacterAppearedAsync 相同
                        foreach (var character in characters[episode.EpisodeID].Where(c => c.CreatorId != episode.AuthorId && CanReceive(c.CreatorId)))
                        {
                            context.Notifications.Add(NotificationBuilder.Create(
                                character.CreatorId,
                                NotificationType.CharacterSubmission,
                                $"你原創的角色〈{NotificationBuilder.Encode(character.Name)}〉在〈{NotificationBuilder.Encode(episode.Title)}〉出場了。",
                                null,
                                url,
                                episode.AuthorId,
                                createdLocal));
                            notifications++;
                        }
                    }

                    await context.SaveChangesAsync(token);
                    await transaction.CommitAsync(token);
                    return (pending.Count, notifications);
                },
                cancellationToken);
        }

        /// <summary>
        /// 章節發布前就標記的出場角色（採用的投稿），依章節分組
        /// </summary>
        /// <param name="episodeIds">章節 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>章節 ID 對應角色名稱與原創者</returns>
        private async Task<ILookup<int, (string Name, string CreatorId)>> LoadScheduledCharactersAsync(IReadOnlyCollection<int> episodeIds, CancellationToken cancellationToken)
        {
            var rows = await context.EpisodeCharacters
                .Where(c => episodeIds.Contains(c.EpisodeId)
                    && c.CreatedAt < c.Episode!.PublishAt
                    && c.Submission!.Status == CharacterSubmissionStatus.Adopted)
                .OrderBy(c => c.EpisodeCharacterId)
                .Select(c => new { c.EpisodeId, c.Submission!.CharacterName, c.Submission.ProfileId })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            return rows.ToLookup(c => c.EpisodeId, c => (c.CharacterName, c.ProfileId));
        }

        /// <summary>
        /// 新文章：追蹤作者的會員。同一位作者這次有好幾篇時，每位收件人只收一則合併的通知
        /// </summary>
        /// <returns>處理完的文章數與發出的通知數</returns>
        private async Task<(int Processed, int Notifications)> NotifyArticlesAsync(DateTime nowUtc, CancellationToken cancellationToken)
        {
            var pending = await context.Profiles
                .SelectMany(p => context.Articles
                    .Where(a => a.ProfileID == p.ProfileID && a.NotifiedAt == null)
                    .OrderBy(a => a.ArticleID)
                    .Take(AuthorBatchSize))
                .OrderBy(a => a.ArticleID)
                .Take(BatchSize)
                .Select(a => new
                {
                    a.ArticleID,
                    a.Title,
                    a.ProfileID,
                    a.CreateTime,
                    // 公告與意見回饋不算作者的作品
                    Hidden = a.IsDeleted || a.Block || a.Type != ArticleType.General,
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (pending.Count == 0)
            {
                return (0, 0);
            }

            var fresh = pending.Where(a => !a.Hidden && ToUtc(a.CreateTime) >= nowUtc - NotifyWindow).ToList();
            var authorIds = fresh.Select(a => a.ProfileID).Distinct().ToList();
            var authorFollowers = await LoadFollowersAsync(f => f.ProfileID != null && authorIds.Contains(f.ProfileID), f => f.ProfileID!, cancellationToken);

            var createdLocal = ToLocal(nowUtc);
            var freshIds = fresh.Select(a => a.ArticleID).ToHashSet();

            // 排程的連線有重試：遇到暫時性錯誤時整個交易重做。上一次其實已經提交時，條件式更新改不到資料，不會再通知
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    DetachPendingNotifications();
                    var notifications = 0;
                    var marked = new List<(int ArticleId, string Title, string AuthorId)>();

                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    foreach (var article in pending)
                    {
                        if (await TryMarkArticleAsync(article.ArticleID, nowUtc, token) && freshIds.Contains(article.ArticleID))
                        {
                            marked.Add((article.ArticleID, article.Title, article.ProfileID));
                        }
                    }

                    foreach (var group in marked.GroupBy(a => a.AuthorId))
                    {
                        var articles = group.ToList();
                        var (title, excerpt, url) = articles.Count == 1
                            ? ($"發表了新文章《{NotificationBuilder.Encode(articles[0].Title)}》", (string?)null, $"/Articles/Details?id={articles[0].ArticleId}")
                            : ($"發表了 {articles.Count} 篇新文章",
                                string.Join("、", articles.Select(a => $"《{a.Title}》")),
                                $"/Identity/Profile/Articles?id={Uri.EscapeDataString(group.Key)}");

                        foreach (var followerId in authorFollowers.GetValueOrDefault(group.Key, []).Where(id => id != group.Key))
                        {
                            context.Notifications.Add(NotificationBuilder.Create(
                                followerId, NotificationType.NewArticle, title, excerpt, url, group.Key, createdLocal));
                            notifications++;
                        }
                    }

                    await context.SaveChangesAsync(token);
                    await transaction.CommitAsync(token);
                    return (pending.Count, notifications);
                },
                cancellationToken);
        }

        /// <summary>
        /// 重做交易之前，丟掉上一次還沒寫入的通知，以及寫入後因為交易回復而不存在的通知，否則會和這次的一起寫進去或互相衝突
        /// </summary>
        private void DetachPendingNotifications()
        {
            foreach (var entry in context.ChangeTracker.Entries<Notification>().Where(e => e.State is EntityState.Added or EntityState.Unchanged).ToList())
            {
                entry.State = EntityState.Detached;
            }
        }

        /// <summary>
        /// 寫入章節的 <c>NotifiedAt</c>；已經被別的排程處理過時回傳 false，就不再發通知
        /// </summary>
        private async Task<bool> TryMarkEpisodeAsync(int episodeId, DateTime nowUtc, CancellationToken cancellationToken)
            => await context.Episodes
                .Where(e => e.EpisodeID == episodeId && e.NotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.NotifiedAt, nowUtc), cancellationToken) == 1;

        /// <summary>
        /// 寫入文章的 <c>NotifiedAt</c>；已經被別的排程處理過時回傳 false，就不再發通知
        /// </summary>
        private async Task<bool> TryMarkArticleAsync(int articleId, DateTime nowUtc, CancellationToken cancellationToken)
            => await context.Articles
                .Where(a => a.ArticleID == articleId && a.NotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.NotifiedAt, nowUtc), cancellationToken) == 1;

        /// <summary>
        /// 依追蹤對象分組的追蹤者
        /// </summary>
        /// <typeparam name="TKey">追蹤對象（作品 ID 或作者 ProfileID）</typeparam>
        /// <param name="filter">要找的追蹤紀錄</param>
        /// <param name="key">追蹤對象</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>追蹤對象對應追蹤者</returns>
        private async Task<Dictionary<TKey, List<string>>> LoadFollowersAsync<TKey>(
            System.Linq.Expressions.Expression<Func<Follow, bool>> filter,
            Func<Follow, TKey> key,
            CancellationToken cancellationToken)
            where TKey : notnull
        {
            var follows = await context.Follows
                .Where(filter)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return follows
                .GroupBy(key)
                .ToDictionary(g => g.Key, g => g.Select(f => f.FollowerID).Distinct().ToList());
        }

        /// <summary>
        /// 把伺服器時間換算成 UTC
        /// </summary>
        private DateTime ToUtc(DateTime serverLocal)
            => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(serverLocal, DateTimeKind.Unspecified), timeZone);

        /// <summary>
        /// 把 UTC 換算成伺服器時間
        /// </summary>
        private DateTime ToLocal(DateTime utc)
            => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone);
    }
}
