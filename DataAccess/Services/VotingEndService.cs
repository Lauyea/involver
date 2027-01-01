using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DataAccess.Services
{
    /// <summary>
    /// Issue #295：結束投票並通知投票者，需要時提醒作者標記排定的下一集。章節頁、投下達到上限的一票、排程三個地方都呼叫這裡，
    /// 用條件式更新把 <c>End</c> 從 false 改成 true，只有真正改到的那一次才寫入結束時間並發通知，同時被結束也只通知一次。
    /// 時間：投票期限是伺服器時間，結束時間與 <paramref name="nowUtc"/> 一類的參數是 UTC，比較前用 <paramref name="timeZone"/> 換算。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="timeZone">伺服器時區（正式環境是台灣時間），用來換算投票期限與通知的建立時間</param>
    public class VotingEndService(ApplicationDbContext context, TimeZoneInfo timeZone)
    {
        /// <summary>
        /// 結束時間早於這麼久以前的投票只結束、不通知：排程上線前就過期卻沒人打開過的投票，或排程停擺很久之後，不發出過時的通知
        /// </summary>
        public static readonly TimeSpan NotifyWindow = TimeSpan.FromDays(3);

        /// <summary>
        /// 排程一次最多處理的投票數
        /// </summary>
        public const int BatchSize = 200;

        /// <summary>
        /// 排程一次替每位作者最多處理的投票數。一位作者同時有很多投票到期時，剩下的由之後的排程接著處理，不會排在其他作者前面
        /// </summary>
        public const int AuthorBatchSize = 20;

        /// <summary>
        /// 排程：結束已經過了期限，或已經達到票數、In 幣上限的投票，每位作者最多 <see cref="AuthorBatchSize"/> 場
        /// </summary>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次結束的投票數</returns>
        public async Task<int> EndDueAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var due = DueVotings(ToLocal(nowUtc));
            var dueIds = await context.Profiles
                .SelectMany(p => due
                    .Where(v => v.Episode!.Novel!.ProfileID == p.ProfileID)
                    .OrderBy(v => v.VotingID)
                    .Take(AuthorBatchSize))
                .OrderBy(v => v.VotingID)
                .Select(v => v.VotingID)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            // 一場投票失敗不擋住其他投票：依 ID 排序，否則每次排程都卡在同一場
            var ended = 0;
            var failures = new List<Exception>();
            foreach (var votingId in dueIds)
            {
                try
                {
                    if (await EndIfDueAsync(votingId, nowUtc, cancellationToken))
                    {
                        ended++;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add(new InvalidOperationException($"結束投票 {votingId} 失敗。", ex));
                }
            }

            if (failures.Count > 0)
            {
                throw new AggregateException($"結束了 {ended} 場投票，{failures.Count} 場失敗。", failures);
            }

            return ended;
        }

        /// <summary>
        /// 結束一部作品所有該結束的投票。新增或編輯章節時，「依投票寫成」只列出已結束的投票，
        /// 投票剛到期、排程還沒跑時要先結束，否則作者選不到（Issue #403）
        /// </summary>
        /// <param name="novelId">作品 ID</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次結束的投票數</returns>
        public async Task<int> EndDueInNovelAsync(int novelId, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var dueIds = await DueVotings(ToLocal(nowUtc))
                .Where(v => v.Episode!.NovelID == novelId)
                .Select(v => v.VotingID)
                .ToListAsync(cancellationToken);

            var ended = 0;
            foreach (var votingId in dueIds)
            {
                if (await EndIfDueAsync(votingId, nowUtc, cancellationToken))
                {
                    ended++;
                }
            }

            return ended;
        }

        /// <summary>
        /// 投票該結束時就結束它：限時投票過了期限，限票數投票的票數達到上限，限總值投票投入的 In 幣達到上限。
        /// 已經結束、還不該結束或找不到時不做任何事
        /// </summary>
        /// <param name="votingId">投票 ID</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次呼叫結束了投票時為 true</returns>
        public async Task<bool> EndIfDueAsync(int votingId, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var voting = await context.Votings
                .Where(v => v.VotingID == votingId)
                .Select(v => new { v.End, v.Limit, v.DeadLine, v.NumberLimit, v.CoinLimit, v.TotalNumber, v.TotalCoins })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (voting == null || voting.End)
            {
                return false;
            }

            DateTime? endedAtUtc = voting.Limit switch
            {
                // 結束時間是期限本身，不是有人打開頁面或排程掃到的時間
                LimitType.Time when voting.DeadLine is { } deadLine && ToUtc(deadLine) <= nowUtc => ToUtc(deadLine),
                LimitType.Number when voting.NumberLimit is { } numberLimit && voting.TotalNumber >= numberLimit
                    => await GetLastVoteAtAsync(votingId, cancellationToken) ?? nowUtc,
                LimitType.Value when voting.CoinLimit is { } coinLimit && voting.TotalCoins >= coinLimit
                    => await GetLastVoteAtAsync(votingId, cancellationToken) ?? nowUtc,
                _ => null,
            };
            if (endedAtUtc == null)
            {
                return false;
            }

            return await TryEndAsync(votingId, endedAtUtc.Value, nowUtc, cancellationToken);
        }

        /// <summary>
        /// 結束投票：只有 <c>End</c> 真的從 false 改成 true 的那一次會寫入結束時間並通知投票者。
        /// 結束時間早於 <see cref="NotifyWindow"/> 的投票只結束、不通知。
        /// 呼叫端已經開了交易時沿用它（例如投票的交易），否則自己開一個，讓結束與通知一起成功或一起失敗
        /// </summary>
        /// <param name="votingId">投票 ID</param>
        /// <param name="endedAtUtc">結束時間（UTC）</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次呼叫結束了投票時為 true；已經被別的地方結束時為 false</returns>
        public async Task<bool> TryEndAsync(int votingId, DateTime endedAtUtc, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            if (context.Database.CurrentTransaction != null)
            {
                return await EndAndNotifyAsync(votingId, endedAtUtc, nowUtc, null, cancellationToken);
            }

            // 排程的連線有重試：遇到暫時性錯誤時整個交易重做。上一次其實已經提交時，條件式更新改不到資料，不會再通知
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    return await EndAndNotifyAsync(votingId, endedAtUtc, nowUtc, transaction, token);
                },
                cancellationToken);
        }

        /// <summary>
        /// 在交易中結束投票並通知（見 <see cref="TryEndAsync"/>）
        /// </summary>
        /// <param name="votingId">投票 ID</param>
        /// <param name="endedAtUtc">結束時間（UTC）</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="ownTransaction">自己開的交易，成功時由這裡提交；沿用呼叫端的交易時為 null</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次呼叫結束了投票時為 true</returns>
        private async Task<bool> EndAndNotifyAsync(
            int votingId, DateTime endedAtUtc, DateTime nowUtc, IDbContextTransaction? ownTransaction, CancellationToken cancellationToken)
        {
            try
            {
                var affected = await context.Votings
                    .Where(v => v.VotingID == votingId && !v.End)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(v => v.End, true)
                        .SetProperty(v => v.EndedAt, endedAtUtc), cancellationToken);
                if (affected != 1)
                {
                    return false;
                }

                if (endedAtUtc >= nowUtc - NotifyWindow)
                {
                    await AddResultNotificationsAsync(votingId, nowUtc, cancellationToken);
                }

                if (ownTransaction != null)
                {
                    await ownTransaction.CommitAsync(cancellationToken);
                }

                return true;
            }
            catch
            {
                // 交易會回復，但還沒寫入的通知留在 DbContext 裡，呼叫端之後的 SaveChanges 會把它們寫進去，
                // 投票卻沒有結束，下次結束時又通知一次
                DetachPendingNotifications();
                throw;
            }
        }

        /// <summary>
        /// 結束投票失敗時，丟掉還沒寫入的通知，以及寫入後因為交易回復而不存在的通知（提交時斷線），重做時才不會和新的衝突
        /// </summary>
        private void DetachPendingNotifications()
        {
            foreach (var entry in context.ChangeTracker.Entries<Notification>().Where(e => e.State is EntityState.Added or EntityState.Unchanged).ToList())
            {
                entry.State = EntityState.Detached;
            }
        }

        /// <summary>
        /// 先提醒作者標記排定的下一集（見 <see cref="RemindAuthorToMarkBasisAsync"/>），
        /// 再通知每位投票者自己的選項是否被選中，連到章節的投票區塊。作品的作者自己投的票不通知；
        /// 章節或作品已刪除，或投票所在的評論被封鎖時不通知。投票是讀者一起決定故事往哪走，不是比賽，
        /// 所以用「被選中／另一種可能」，不用勝負的說法（Issue #299）
        /// </summary>
        private async Task AddResultNotificationsAsync(int votingId, DateTime nowUtc, CancellationToken cancellationToken)
        {
            var voting = await context.Votings
                .Where(v => v.VotingID == votingId)
                .Select(v => new
                {
                    v.Title,
                    v.Policy,
                    v.EpisodeID,
                    EpisodeTitle = v.Episode!.Title,
                    v.Episode.NovelID,
                    Hidden = v.Episode.IsDeleted || v.Episode.Novel!.IsDeleted || v.Episode.Novel.Block
                        || (v.CommentID != null && v.Comment!.Block),
                    NovelTitle = v.Episode.Novel!.Title,
                    AuthorId = v.Episode.Novel.ProfileID,
                    // 被撤銷的票不算票數
                    Options = v.NormalOptions!
                        .Select(o => new { o.NormalOptionID, o.Content, o.TotalCoins, Votes = o.Votes!.Count(x => x.RevokedAt == null) })
                        .ToList(),
                })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (voting == null || voting.Hidden)
            {
                return;
            }

            var votes = await context.Votes
                .Where(v => v.RevokedAt == null
                    && v.OwnerID != null
                    && v.OwnerID != voting.AuthorId
                    && v.NormalOptionID != null
                    && v.NormalOption!.VotingID == votingId)
                .Select(v => new { OwnerID = v.OwnerID!, OptionId = v.NormalOptionID!.Value })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (votes.Count == 0)
            {
                return;
            }

            var subject = $"《{NotificationBuilder.Encode(voting.NovelTitle)}》〈{NotificationBuilder.Encode(voting.EpisodeTitle)}〉的投票「{NotificationBuilder.Encode(voting.Title)}」";
            await RemindAuthorToMarkBasisAsync(votingId, voting.NovelID, voting.EpisodeID, voting.AuthorId, subject, nowUtc, cancellationToken);

            // 私人房間只通知還是成員的投票者（Issue #396）
            var audience = await PrivateNovelAudience.LoadAsync(context, [voting.NovelID], cancellationToken);
            var recipients = votes
                .Where(v => audience.Includes(voting.NovelID, v.OwnerID))
                .DistinctBy(v => v.OwnerID)
                .ToList();
            if (recipients.Count == 0)
            {
                return;
            }

            var episodeNumber = await context.Episodes
                .WherePublished(nowUtc)
                .Where(e => e.NovelID == voting.NovelID && !e.IsDeleted && e.EpisodeID <= voting.EpisodeID)
                .CountAsync(cancellationToken);
            var options = voting.Options.ToDictionary(o => o.NormalOptionID, o => o.Content);
            var leaders = VotingOutcome.GetLeaders(
                voting.Policy,
                voting.Options.Select(o => new OptionTally(o.NormalOptionID, o.Content, o.Votes, o.TotalCoins)));
            var leaderIds = leaders.Select(o => o.OptionId).ToHashSet();
            var excerpt = leaders.Count == 1
                ? $"《{voting.Title}》選中的是「{leaders[0].Content}」"
                : $"《{voting.Title}》{string.Join("、", leaders.Select(o => $"「{o.Content}」"))}一樣多票";
            var url = $"/Episodes/Details?id={voting.EpisodeID}#voting-{votingId}";
            var createdLocal = ToLocal(nowUtc);

            // 每人只投一張票；保險起見同一個人只通知一次
            foreach (var vote in recipients)
            {
                var outcome = !leaderIds.Contains(vote.OptionId)
                    ? "成了另一種可能"
                    : leaders.Count == 1 ? "被選中了" : "和其他選項一樣多票";
                var title = $"你在《{NotificationBuilder.Encode(voting.NovelTitle)}》第 {episodeNumber} 集投的「{NotificationBuilder.Encode(options.GetValueOrDefault(vote.OptionId))}」{outcome}";
                context.Notifications.Add(NotificationBuilder.Create(
                    vote.OwnerID, NotificationType.VotingResult, title, excerpt, url, null, createdLocal));
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// 投票結束時，提醒作者標記已經排定的下一集是不是依這場投票寫成。只能標記已經結束的投票，
        /// 所以投票結束前就排定的章節選不到；忘了回來標記，投票者就收不到「依你參與的投票寫成」的通知（<see cref="FollowUpdateNotifier"/>）。
        /// 只提醒、不替作者標記。下一集是投票所在章節之後、還沒發布也沒有標記的章節中，最早發布的一集；
        /// 沒有這樣的章節，或這場投票已經被標記時不提醒。同一集已經有還沒讀的提醒時更新它，不另外新增
        /// </summary>
        /// <param name="votingId">投票 ID</param>
        /// <param name="novelId">作品 ID</param>
        /// <param name="episodeId">投票所在的章節 ID</param>
        /// <param name="authorId">作品的作者</param>
        /// <param name="subject">通知裡對這場投票的稱呼（已編碼）</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task RemindAuthorToMarkBasisAsync(
            int votingId, int novelId, int episodeId, string authorId, string subject, DateTime nowUtc, CancellationToken cancellationToken)
        {
            var next = await context.Episodes
                .Where(e => e.NovelID == novelId
                    && e.EpisodeID > episodeId
                    && !e.IsDeleted
                    && e.PublishAt > nowUtc
                    && e.BasedOnVotingID == null
                    && !context.Episodes.Any(marked => marked.BasedOnVotingID == votingId && !marked.IsDeleted))
                .OrderBy(e => e.PublishAt)
                .ThenBy(e => e.EpisodeID)
                .Select(e => new { e.EpisodeID, e.Title, PublishAt = e.PublishAt!.Value })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (next == null)
            {
                return;
            }

            // 和編輯頁的發布時間一樣顯示台灣時間。不寫「下一集」：中間可能有已經標記其他投票的章節
            var schedule = $"〈{NotificationBuilder.Encode(next.Title)}〉排定 {EpisodePublishing.UtcToTaiwan(next.PublishAt):MM/dd HH:mm} 發布";
            var url = $"/Episodes/Edit?id={next.EpisodeID}";
            var createdLocal = ToLocal(nowUtc);

            // 直接更新資料庫：追蹤中的修改在交易回復後還會留在 DbContext，被呼叫端之後的 SaveChanges 寫進去
            var mergedTitle = $"{subject}等投票結束了。{schedule}，如果是依其中一場投票寫成，請到編輯頁標記";
            var merged = await context.Notifications
                .Where(n => n.ProfileID == authorId && !n.IsRead && n.Type == NotificationType.VotingResult && n.Url == url)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Title, mergedTitle)
                    .SetProperty(n => n.CreatedDate, createdLocal), cancellationToken);
            if (merged > 0)
            {
                return;
            }

            context.Notifications.Add(NotificationBuilder.Create(
                authorId,
                NotificationType.VotingResult,
                $"{subject}結束了。{schedule}，如果是依這場投票寫成，請到編輯頁標記",
                "標記後，投票的讀者會在發布時收到通知",
                url,
                null,
                createdLocal));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <summary>
        /// 最後一張票的時間（達到上限的那一票，撤銷的票也算）；舊資料沒有投票時間時為 null
        /// </summary>
        private async Task<DateTime?> GetLastVoteAtAsync(int votingId, CancellationToken cancellationToken)
        {
            return await context.Votes
                .Where(v => v.NormalOptionID != null && v.NormalOption!.VotingID == votingId)
                .MaxAsync(v => v.CreatedAt, cancellationToken);
        }

        /// <summary>
        /// 還沒結束、但已經過了期限，或已經達到票數、In 幣上限的投票
        /// </summary>
        /// <param name="nowLocal">現在時間（伺服器時間，投票期限用的時區）</param>
        /// <returns>該結束的投票查詢</returns>
        private IQueryable<Voting> DueVotings(DateTime nowLocal)
            => context.Votings
                .Where(v => !v.End
                    && ((v.Limit == LimitType.Time && v.DeadLine != null && v.DeadLine <= nowLocal)
                        || (v.Limit == LimitType.Number && v.NumberLimit != null && v.TotalNumber >= v.NumberLimit)
                        || (v.Limit == LimitType.Value && v.CoinLimit != null && v.TotalCoins >= v.CoinLimit)));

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
