using System.Net;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.NotificationSetterService
{
    /// <inheritdoc cref="INotificationSetter"/>
    public class NotificationSetter(ApplicationDbContext context) : INotificationSetter
    {
        /// <summary>
        /// 通知摘要從內容截取的字數（不含結尾的「...」）
        /// </summary>
        private const int ExcerptLength = 60;

        /// <inheritdoc />
        public async Task ForCommentAsync(Comment comment, CancellationToken cancellationToken = default)
        {
            var target = await CommentTargets.ResolveAsync(context, comment, cancellationToken);

            // 作品不存在，或作者評論自己的作品時不通知
            if (target == null || string.IsNullOrEmpty(target.OwnerId) || target.OwnerId == comment.ProfileID)
            {
                return;
            }

            context.Notifications.Add(Create(
                target.OwnerId,
                NotificationType.Comment,
                $"評論了你的{target.KindLabel}《{Encode(target.Title)}》",
                ToExcerpt(comment.Content),
                target.CommentUrl(comment.CommentID),
                comment.ProfileID));

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForAnkaOpenedAsync(int commentId, CancellationToken cancellationToken = default)
        {
            if (await FindRoundAsync(commentId, cancellationToken) is { AnkaDeadline: not null } round)
            {
                await NotifyRoundOpenedAsync(round, NotificationType.AnkaOpened, round.AnkaTitle, round.Target.CommentUrl(commentId), cancellationToken);
            }
        }

        /// <inheritdoc />
        public async Task ForVotingOpenedAsync(int commentId, CancellationToken cancellationToken = default)
        {
            if (await FindRoundAsync(commentId, cancellationToken) is { Voting: not null } round)
            {
                var url = $"{round.Target.DetailsUrl}#voting-{round.Voting.VotingId}";
                await NotifyRoundOpenedAsync(round, NotificationType.VotingOpened, round.VotingTitle, url, cancellationToken);
            }
        }

        /// <summary>
        /// 作者開了新的回合（安價或評論投票）：通知追蹤者與這一章參加過的人。同一章未讀的回合通知只保留一則，內容是最新的回合
        /// </summary>
        /// <param name="round">開回合的評論</param>
        /// <param name="type">通知種類</param>
        /// <param name="title">通知標題（HTML）</param>
        /// <param name="url">通知連到的位置</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task NotifyRoundOpenedAsync(RoundInfo round, NotificationType type, string title, string url, CancellationToken cancellationToken)
        {
            var nowUtc = DateTime.UtcNow;

            // 排定中的章節讀者還看不到，發布時會有新章節的通知
            if (round.IsHidden || round.PublishAt > nowUtc)
            {
                return;
            }

            // 章節剛發布、新章節的通知還沒送出（排程每 10 分鐘一次）：追蹤者會從那一則看到第一個回合
            var isEpisodeNoticePending = round.NotifiedAt == null && round.PublishAt >= nowUtc - FollowUpdateNotifier.NotifyWindow;
            if (isEpisodeNoticePending && !await context.Comments
                .AnyAsync(c => c.EpisodeID == round.EpisodeId && c.CommentID != round.CommentId && (c.AnkaDeadline != null || c.Voting != null), cancellationToken))
            {
                return;
            }

            var followerIds = context.Follows
                .Where(f => f.NovelID == round.NovelId)
                .Select(f => f.FollowerID);
            var ankaSubmitterIds = context.Messages
                .Where(m => m.IsAnka && m.ProfileID != null && m.Comment.EpisodeID == round.EpisodeId)
                .Select(m => m.ProfileID);
            var voterIds = context.Votes
                .Where(v => v.OwnerID != null && v.NormalOption.Voting.EpisodeID == round.EpisodeId)
                .Select(v => v.OwnerID);
            // Union 會去掉重複的人
            var recipients = followerIds
                .Union(ankaSubmitterIds)
                .Union(voterIds)
                .Where(id => id != round.AuthorId);

            // 私人房間只通知成員：追蹤與參加過的紀錄裡可能有已經離開的人（Issue #396）
            var audience = await PrivateNovelAudience.LoadAsync(context, [round.NovelId], cancellationToken);
            var recipientIds = (await recipients.ToListAsync(cancellationToken))
                .Where(id => audience.Includes(round.NovelId, id))
                .ToList();

            // 錨點前面的網址相同就是同一章；含有「#」，不會把章節 1 和 12 當成同一章
            var episodeUrlPrefix = $"{round.Target.DetailsUrl}#";
            var unreadByReader = (await context.Notifications
                    .Where(n => (n.Type == NotificationType.AnkaOpened || n.Type == NotificationType.VotingOpened)
                        && !n.IsRead
                        && n.Url.StartsWith(episodeUrlPrefix)
                        && recipients.Contains(n.ProfileID))
                    .ToListAsync(cancellationToken))
                .GroupBy(n => n.ProfileID)
                .ToDictionary(g => g.Key, g => g.MaxBy(n => n.Id));

            foreach (var recipientId in recipientIds)
            {
                var notification = Create(recipientId, type, title, ToExcerpt(round.Content), url, round.AuthorId);

                AddOrUpdate(unreadByReader.GetValueOrDefault(recipientId), notification);
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForAnkaDeadlineChangedAsync(int commentId, CancellationToken cancellationToken = default)
        {
            var round = await FindRoundAsync(commentId, cancellationToken);
            if (round?.AnkaDeadline == null)
            {
                return;
            }

            var url = round.Target.CommentUrl(commentId);
            await context.Notifications
                .Where(n => n.Type == NotificationType.AnkaOpened && !n.IsRead && n.Url == url)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.Title, round.AnkaTitle), cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForReplyAsync(Message message, CancellationToken cancellationToken = default)
        {
            // 通知會寫出作品標題與回覆內容，收件人打不開的作品（例如還沒發布的章節）不通知。
            // 用回覆的人判斷作品能不能互動，私人房間的收件人另外在下面篩選
            var nowUtc = DateTime.UtcNow;
            var comment = await context.Comments
                .WhereInteractable(message.ProfileID, nowUtc)
                .Where(c => c.EpisodeID == null || c.Episode.PublishAt == null || c.Episode.PublishAt <= nowUtc)
                .Where(c => c.CommentID == message.CommentID)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            if (comment == null)
            {
                return;
            }

            var target = await CommentTargets.ResolveAsync(context, comment, cancellationToken);

            if (target == null)
            {
                return;
            }

            var canReceive = await GetRecipientFilterAsync(comment.CommentID, cancellationToken);
            var actorId = message.ProfileID;
            var url = target.RepliesUrl(comment.CommentID, message.MessageID);
            var excerpt = ToExcerpt(message.Content);
            var workTitle = $"{target.KindLabel}《{Encode(target.Title)}》";

            var recipients = new List<ReplyRecipient>();

            // 評論者：有人在你的評論底下留言
            if (comment.ProfileID != actorId)
            {
                recipients.Add(new ReplyRecipient(comment.ProfileID, null));
            }

            // 之前在同一則評論留言過的人：讓對話可以接續下去。
            // 安價是交給評論者抽選的，不是接續對話：只通知評論者，否則每多一則安價，先前提過安價的人都會再收到一則
            if (!message.IsAnka)
            {
                recipients.AddRange(await context.Messages
                    .Where(m => m.CommentID == comment.CommentID
                        && m.MessageID != message.MessageID
                        && m.ProfileID != null
                        && m.ProfileID != actorId
                        && m.ProfileID != comment.ProfileID)
                    .GroupBy(m => m.ProfileID)
                    .Select(g => new ReplyRecipient(g.Key, g.Min(m => m.MessageID)))
                    .ToListAsync(cancellationToken));
            }

            recipients.RemoveAll(r => !canReceive(r.ProfileId));
            if (recipients.Count == 0)
            {
                return;
            }

            // 同一則評論還沒讀的留言通知只留一則，內容是最新的留言（Issue #487）
            var urlPrefix = target.RepliesUrlPrefix(comment.CommentID);
            var recipientIds = recipients.Select(r => r.ProfileId).ToList();
            var unreadByRecipient = (await context.Notifications
                    .Where(n => n.Type == NotificationType.Reply
                        && !n.IsRead
                        && n.Url.StartsWith(urlPrefix)
                        && recipientIds.Contains(n.ProfileID))
                    .OrderByDescending(n => n.Id)
                    .ToListAsync(cancellationToken))
                .ToLookup(n => n.ProfileID);
            var actorCounts = await CountUnreadReplyActorsAsync(
                message,
                [.. recipients.Where(r => unreadByRecipient.Contains(r.ProfileId))],
                urlPrefix,
                cancellationToken);

            var extraIds = new List<int>();
            foreach (var recipient in recipients)
            {
                // 畫面會接在最新留言的人後面，例如「小明 等 3 人在你對章節《…》的評論底下留言」
                var others = actorCounts.GetValueOrDefault(recipient.ProfileId, 1) is > 1 and var count ? $"等 {count} 人" : null;
                var title = recipient.IsCommenter
                    ? $"{others}在你對{workTitle}的評論底下留言"
                    : $"{others ?? "也"}在{workTitle}的一則評論底下留言";

                var unread = unreadByRecipient[recipient.ProfileId].ToList();
                AddOrUpdate(unread.FirstOrDefault(), Create(recipient.ProfileId, NotificationType.Reply, title, excerpt, url, actorId));
                extraIds.AddRange(unread.Skip(1).Select(n => n.Id));
            }

            await context.SaveChangesAsync(cancellationToken);

            // 合併之前留下的，或兩則留言同時送出而多出來的未讀通知。直接在資料庫刪除，別的請求先刪掉也不會失敗
            if (extraIds.Count > 0)
            {
                await context.Notifications
                    .Where(n => extraIds.Contains(n.Id) && !n.IsRead)
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }

        /// <summary>
        /// 留言通知的收件人
        /// </summary>
        /// <param name="ProfileId">會員 ID</param>
        /// <param name="FirstMessageId">他在這則評論底下的第一則留言，之後的留言才會通知他；評論者為 null，全部都會通知</param>
        private sealed record ReplyRecipient(string ProfileId, int? FirstMessageId)
        {
            /// <summary>
            /// 是不是評論者本人
            /// </summary>
            public bool IsCommenter => FirstMessageId == null;
        }

        /// <summary>
        /// 算出合併後的通知包含幾個人的留言：從每個收件人上次讀過的留言通知之後算起，包含最新的這一則
        /// </summary>
        /// <param name="message">最新的留言</param>
        /// <param name="recipients">有未讀通知的收件人</param>
        /// <param name="urlPrefix">這則評論的留言通知，網址共同的開頭</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>收件人對應的人數</returns>
        private async Task<Dictionary<string, int>> CountUnreadReplyActorsAsync(Message message, IReadOnlyCollection<ReplyRecipient> recipients, string urlPrefix, CancellationToken cancellationToken)
        {
            if (recipients.Count == 0)
            {
                return [];
            }

            var recipientIds = recipients.Select(r => r.ProfileId).ToList();
            var readNotices = (await context.Notifications
                    .Where(n => n.Type == NotificationType.Reply
                        && n.IsRead
                        && n.Url.StartsWith(urlPrefix)
                        && recipientIds.Contains(n.ProfileID))
                    .Select(n => new { n.ProfileID, n.Url, n.CreatedDate })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .Select(n => (n.ProfileID, n.CreatedDate, MessageId: int.TryParse(n.Url.AsSpan(urlPrefix.Length).TrimStart('-'), out var id) ? id : (int?)null))
                .ToLookup(n => n.ProfileID);

            // 2027-01-01 以前的通知網址沒有留言 ID，改用通知的時間判斷讀到哪裡
            var ranges = recipients
                .Select(r => (
                    Recipient: r,
                    AfterId: Math.Max(r.FirstMessageId ?? 0, readNotices[r.ProfileId].Max(n => n.MessageId) ?? 0),
                    AfterTime: readNotices[r.ProfileId].Where(n => n.MessageId == null).Max(n => (DateTime?)n.CreatedDate) ?? DateTime.MinValue))
                .ToList();
            var minAfterId = ranges.Min(r => r.AfterId);
            var replies = await context.Messages
                .Where(m => m.CommentID == message.CommentID
                    && m.MessageID > minAfterId
                    && m.MessageID <= message.MessageID
                    && m.ProfileID != null
                    && !m.Block)
                .Select(m => new { m.MessageID, m.ProfileID, m.UpdateTime, m.IsAnka })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            // 安價只通知評論者，其他人的人數不算
            return ranges.ToDictionary(
                r => r.Recipient.ProfileId,
                r => replies
                    .Where(m => m.MessageID > r.AfterId && m.UpdateTime > r.AfterTime)
                    .Where(m => m.ProfileID != r.Recipient.ProfileId && (r.Recipient.IsCommenter || !m.IsAnka))
                    .Select(m => m.ProfileID)
                    .Distinct()
                    .Count());
        }

        /// <inheritdoc />
        public async Task ForCommentAgreedAsync(Comment comment, string agreerId, List<Toast> toasts, CancellationToken cancellationToken = default)
        {
            var target = await CommentTargets.ResolveAsync(context, comment, cancellationToken);

            if (target != null && (await GetRecipientFilterAsync(comment.CommentID, cancellationToken))(comment.ProfileID))
            {
                await AddAgreedOnceAsync(Create(
                    comment.ProfileID,
                    NotificationType.CommentAgreed,
                    $"讚了你對{target.KindLabel}《{Encode(target.Title)}》的評論",
                    ToExcerpt(comment.Content),
                    target.CommentUrl(comment.CommentID),
                    agreerId), cancellationToken);
            }

            AddAchievements(comment.ProfileID, toasts);

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForReplyAgreedAsync(Message message, string agreerId, List<Toast> toasts, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(message.ProfileID))
            {
                return;
            }

            var target = await CommentTargets.ResolveAsync(context, message.CommentID, cancellationToken);

            if (target != null && (await GetRecipientFilterAsync(message.CommentID, cancellationToken))(message.ProfileID))
            {
                await AddAgreedOnceAsync(Create(
                    message.ProfileID,
                    NotificationType.ReplyAgreed,
                    $"讚了你在{target.KindLabel}《{Encode(target.Title)}》的留言",
                    ToExcerpt(message.Content),
                    target.RepliesUrl(message.CommentID, message.MessageID),
                    agreerId), cancellationToken);
            }

            AddAchievements(message.ProfileID, toasts);

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForFeedbackAcceptAsync(int feedbackId, string feedbackTitle, string userId, List<Toast> toasts, CancellationToken cancellationToken = default)
        {
            context.Notifications.Add(Create(
                userId,
                NotificationType.FeedbackAccepted,
                $"你的意見回饋《{Encode(feedbackTitle)}》已被接受，謝謝你的建議！",
                null,
                $"/{Parameters.Feedbacks}/Details?id={feedbackId}",
                null));

            AddAchievements(userId, toasts);

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForAchievementsAsync(string userId, List<Toast> toasts, CancellationToken cancellationToken = default)
        {
            if (toasts is not { Count: > 0 })
            {
                return;
            }

            AddAchievements(userId, toasts);
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForVotesRevokedAsync(string ownerId, string votingTitle, int count, bool restored, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(ownerId) || count <= 0)
            {
                return;
            }

            var title = restored
                ? $"你的投票《{Encode(votingTitle)}》有 {count} 票恢復計算，結果可能和結束時不同。"
                : $"你的投票《{Encode(votingTitle)}》有 {count} 票因投票者的帳號被停權而撤銷，結果可能和結束時不同。";
            context.Notifications.Add(Create(ownerId, NotificationType.General, title, null, "/Creator/Readers", null));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForCoreReaderAddedAsync(string readerId, string authorId, int seriesId, string seriesTitle, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(readerId) || readerId == authorId)
            {
                return;
            }

            await AddOrUpdateUnreadAsync(Create(
                readerId,
                NotificationType.CoreReader,
                $"把你設為《{Encode(seriesTitle)}》的核心讀者，你在系列裡的評論會顯示核心讀者標記。",
                null,
                $"/Series/{seriesId}",
                authorId), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForCoreReaderRemovedAsync(string readerId, int seriesId, string seriesTitle, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(readerId))
            {
                return;
            }

            await AddOrUpdateUnreadAsync(Create(
                readerId,
                NotificationType.CoreReader,
                $"《{Encode(seriesTitle)}》的核心讀者名單有了調整，謝謝你一路以來的參與。已經送出的投稿與提案，作者會照常處理。",
                null,
                $"/Series/{seriesId}",
                null), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForNovelMemberJoinedAsync(string authorId, string memberId, int novelId, string novelTitle, CancellationToken cancellationToken = default)
        {
            var url = $"/Novels/Details/{novelId}#members";

            // 退出再加入時連結仍然有效；同一位成員還有未讀的加入通知就不再新增，避免洗版
            var isNotified = await context.Notifications
                .AnyAsync(n => n.ProfileID == authorId && !n.IsRead && n.Type == NotificationType.NovelMembership && n.Url == url && n.ActorID == memberId, cancellationToken);
            if (isNotified)
            {
                return;
            }

            context.Notifications.Add(Create(
                authorId,
                NotificationType.NovelMembership,
                $"加入了《{Encode(novelTitle)}》，成為作品的成員。",
                null,
                url,
                memberId));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForNovelOpenedAsync(int novelId, CancellationToken cancellationToken = default)
        {
            var members = await context.NovelMembers
                .Where(m => m.NovelId == novelId)
                .Select(m => new { m.ProfileId, m.Novel!.Title, m.Novel.ProfileID })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            foreach (var member in members)
            {
                context.Notifications.Add(Create(
                    member.ProfileId,
                    NotificationType.NovelMembership,
                    $"把《{Encode(member.Title)}》改成公開了，裡面的留言所有人都看得到。事先沒有說明的話，可以到「回報與意見」檢舉。",
                    null,
                    $"/Novels/Details/{novelId}",
                    member.ProfileID));
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForNovelMemberRemovedAsync(string memberId, string authorId, string novelTitle, CancellationToken cancellationToken = default)
        {
            context.Notifications.Add(Create(
                memberId,
                NotificationType.NovelMembership,
                $"《{Encode(novelTitle)}》的成員名單有調整，你目前不是這部作品的成員。之前的留言會保留。",
                null,
                $"/Identity/Profile/Index?id={authorId}",
                null));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForCharacterSubmittedAsync(string authorId, string readerId, int novelId, string novelTitle, string characterName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(authorId) || authorId == readerId)
            {
                return;
            }

            context.Notifications.Add(Create(
                authorId,
                NotificationType.CharacterSubmission,
                $"投稿了角色〈{Encode(characterName)}〉到《{Encode(novelTitle)}》的角色募集。",
                null,
                $"/Creator/Recruitment?novelId={novelId}",
                readerId));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForCharacterReviewedAsync(string readerId, string authorId, int novelId, string novelTitle, string characterName, bool adopted, string note, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(readerId) || readerId == authorId)
            {
                return;
            }

            var title = adopted
                ? $"採用了你為《{Encode(novelTitle)}》設計的角色〈{Encode(characterName)}〉。角色出場時，章節會標明你是原創者。"
                : $"這次《{Encode(novelTitle)}》沒有採用你設計的角色〈{Encode(characterName)}〉。謝謝你的投稿，期待你下次的點子。";
            context.Notifications.Add(Create(
                readerId,
                NotificationType.CharacterSubmission,
                title,
                ToExcerpt(note),
                $"/Novels/Recruitment/{novelId}",
                authorId));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task ForCharacterAppearedAsync(string readerId, string authorId, int episodeId, string episodeTitle, string characterName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(readerId) || readerId == authorId)
            {
                return;
            }

            // 同一個角色在同一章的出場只通知一次：作者取消標記後再標記時不再通知。章節標題可能改過，所以只比對角色與章節
            var titlePrefix = $"你原創的角色〈{Encode(characterName)}〉在〈";
            var title = $"{titlePrefix}{Encode(episodeTitle)}〉出場了。";
            var url = $"/Episodes/Details?id={episodeId}";
            var isNotified = await context.Notifications
                .AnyAsync(n => n.ProfileID == readerId && n.Type == NotificationType.CharacterSubmission && n.Url == url && n.Title.StartsWith(titlePrefix), cancellationToken);
            if (isNotified)
            {
                return;
            }

            context.Notifications.Add(Create(readerId, NotificationType.CharacterSubmission, title, null, url, authorId));
            await context.SaveChangesAsync(cancellationToken);
        }

        /// <inheritdoc />
        public async Task<int> ForResultCitedAsync(IReadOnlyCollection<CitationNotice> notices, string authorId, int episodeId, string episodeTitle, CancellationToken cancellationToken = default)
        {
            var url = $"/Episodes/Details?id={episodeId}";
            var pending = notices
                .Where(n => !string.IsNullOrEmpty(n.ReaderId) && n.ReaderId != authorId)
                .Select(n => (n.ReaderId, Title: n.OptionContent == null
                    ? $"你 Involve 過的支線《{Encode(n.SideStoryTitle)}》，被主線〈{Encode(episodeTitle)}〉引用了。"
                    : $"你在《{Encode(n.SideStoryTitle)}》的〈{Encode(n.VotingTitle)}〉選的「{Encode(n.OptionContent)}」寫進了故事，主線〈{Encode(episodeTitle)}〉引用了這個結果。"))
                .ToList();
            if (pending.Count == 0)
            {
                return 0;
            }

            // 作者取消引用後再引用同一個結果時，已經收過同一則通知的讀者不再通知；
            // 內容不同時（引用了另一個結果，或標題改過），同一章還沒讀的通知更新成最新的內容，不另外新增
            var readerIds = pending.Select(p => p.ReaderId).ToList();
            var existing = (await context.Notifications
                    .Where(n => n.Type == NotificationType.ResultCited && n.Url == url && readerIds.Contains(n.ProfileID))
                    .ToListAsync(cancellationToken))
                .ToLookup(n => n.ProfileID);

            var notified = 0;
            foreach (var (readerId, title) in pending.Where(p => !existing[p.ReaderId].Any(n => n.Title == p.Title)))
            {
                AddOrUpdate(existing[readerId].Where(n => !n.IsRead).MaxBy(n => n.Id), Create(readerId, NotificationType.ResultCited, title, null, url, authorId));
                notified++;
            }

            if (notified > 0)
            {
                await context.SaveChangesAsync(cancellationToken);
            }

            return notified;
        }

        /// <summary>
        /// 作者開了回合（安價或投票）的評論，以及產生通知需要的章節與作品資料
        /// </summary>
        /// <param name="CommentId">評論 ID</param>
        /// <param name="Content">評論內容（HTML）；這一回合的問題通常寫在開頭</param>
        /// <param name="AnkaDeadline">安價的截止時間（伺服器時間）；沒有開放安價時為 null</param>
        /// <param name="Voting">放在評論裡的投票；沒有時為 null</param>
        /// <param name="EpisodeId">章節 ID</param>
        /// <param name="EpisodeTitle">章節標題</param>
        /// <param name="PublishAt">章節的發布時間（UTC）</param>
        /// <param name="NotifiedAt">新章節通知送出的時間（UTC）；還沒送出時為 null</param>
        /// <param name="NovelId">作品 ID</param>
        /// <param name="NovelTitle">作品標題</param>
        /// <param name="AuthorId">作品的作者</param>
        /// <param name="IsHidden">評論被封鎖，或章節、作品已刪除或被封鎖，讀者看不到</param>
        private sealed record RoundInfo(int CommentId, string Content, DateTime? AnkaDeadline, RoundVoting Voting, int EpisodeId, string EpisodeTitle, DateTime? PublishAt, DateTime? NotifiedAt, int NovelId, string NovelTitle, string AuthorId, bool IsHidden)
        {
            /// <summary>
            /// 回合所在的章節頁
            /// </summary>
            public CommentTarget Target => new(Parameters.Episodes, EpisodeId, "章節", EpisodeTitle, AuthorId);

            /// <summary>
            /// 開放安價的通知標題，畫面會接在作者名稱後面
            /// </summary>
            public string AnkaTitle => $"在{Work}開放安價，{AnkaDeadline:MM/dd HH:mm} 截止";

            /// <summary>
            /// 新增投票的通知標題，畫面會接在作者名稱後面
            /// </summary>
            public string VotingTitle => $"在{Work}開放投票「{Encode(Voting.Title)}」{(Voting.ClosingText.Length == 0 ? string.Empty : $"，{Voting.ClosingText}")}";

            /// <summary>
            /// 作品與章節的標題
            /// </summary>
            private string Work => $"《{Encode(NovelTitle)}》〈{Encode(EpisodeTitle)}〉";
        }

        /// <summary>
        /// 放在評論裡的投票，產生通知需要的欄位
        /// </summary>
        /// <param name="VotingId">投票 ID</param>
        /// <param name="Title">投票標題</param>
        /// <param name="Limit">限制</param>
        /// <param name="DeadLine">期限（伺服器時間）</param>
        /// <param name="NumberLimit">人數上限</param>
        /// <param name="CoinLimit">In 幣上限</param>
        private sealed record RoundVoting(int VotingId, string Title, LimitType Limit, DateTime? DeadLine, int? NumberLimit, int? CoinLimit)
        {
            /// <summary>
            /// 截止條件；限時投票沒有期限時是空字串
            /// </summary>
            public string ClosingText => CountdownHelper.GetVotingClosingText(Limit, DeadLine, NumberLimit, CoinLimit, "MM/dd HH:mm");
        }

        /// <summary>
        /// 讀取章節評論上的回合
        /// </summary>
        /// <param name="commentId">評論 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>評論與它的安價或投票；評論不存在或不在章節上時為 null</returns>
        private Task<RoundInfo> FindRoundAsync(int commentId, CancellationToken cancellationToken) => context.Comments
            .Where(c => c.CommentID == commentId && c.EpisodeID != null)
            .Select(c => new RoundInfo(
                c.CommentID,
                c.Content,
                c.AnkaDeadline,
                c.Voting == null ? null : new RoundVoting(c.Voting.VotingID, c.Voting.Title, c.Voting.Limit, c.Voting.DeadLine, c.Voting.NumberLimit, c.Voting.CoinLimit),
                c.EpisodeID.Value,
                c.Episode.Title,
                c.Episode.PublishAt,
                c.Episode.NotifiedAt,
                c.Episode.NovelID,
                c.Episode.Novel.Title,
                c.Episode.Novel.ProfileID,
                c.Block || c.Episode.IsDeleted || c.Episode.Novel.IsDeleted || c.Episode.Novel.Block))
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        /// <summary>
        /// 評論所在的作品是私人房間時，只有作者與成員能收到通知（Issue #396）
        /// </summary>
        /// <param name="commentId">評論 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>會員能不能收到這個作品的通知；文章與公開的小說一律可以</returns>
        private async Task<Func<string, bool>> GetRecipientFilterAsync(int commentId, CancellationToken cancellationToken)
        {
            var novelId = await context.Comments
                .Where(c => c.CommentID == commentId)
                .Select(c => c.NovelID ?? (int?)c.Episode.NovelID)
                .FirstOrDefaultAsync(cancellationToken);
            if (novelId is not { } id)
            {
                return _ => true;
            }

            var audience = await PrivateNovelAudience.LoadAsync(context, [id], cancellationToken);
            return profileId => audience.Includes(id, profileId);
        }

        /// <summary>
        /// 按讚通知：同一個對象還有未讀的同種通知時不再新增，避免連續被讚時洗版
        /// </summary>
        /// <param name="notification">要新增的通知</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task AddAgreedOnceAsync(Notification notification, CancellationToken cancellationToken)
        {
            var exists = await context.Notifications
                .AnyAsync(n => n.ProfileID == notification.ProfileID
                    && !n.IsRead
                    && n.Type == notification.Type
                    && n.Url == notification.Url
                    && n.Excerpt == notification.Excerpt, cancellationToken);

            if (!exists)
            {
                context.Notifications.Add(notification);
            }
        }

        /// <summary>
        /// 同一個收件人、同一種、連到同一頁的通知還沒讀時，更新成最新的內容，不另外新增；讀過之後才會再新增一則
        /// </summary>
        /// <param name="notification">最新的通知</param>
        /// <param name="cancellationToken">取消權杖</param>
        private async Task AddOrUpdateUnreadAsync(Notification notification, CancellationToken cancellationToken)
        {
            var unread = await context.Notifications
                .Where(n => n.ProfileID == notification.ProfileID
                    && !n.IsRead
                    && n.Type == notification.Type
                    && n.Url == notification.Url)
                .OrderByDescending(n => n.Id)
                .FirstOrDefaultAsync(cancellationToken);
            AddOrUpdate(unread, notification);
        }

        /// <summary>
        /// 有還沒讀的同類通知時更新它，否則新增
        /// </summary>
        /// <param name="unread">還沒讀的同類通知（追蹤中）；沒有時為 null</param>
        /// <param name="notification">最新的通知</param>
        private void AddOrUpdate(Notification unread, Notification notification)
        {
            if (unread == null)
            {
                context.Notifications.Add(notification);
                return;
            }

            unread.Type = notification.Type;
            unread.Title = notification.Title;
            unread.Excerpt = notification.Excerpt;
            unread.Url = notification.Url;
            unread.ActorID = notification.ActorID;
            unread.CreatedDate = notification.CreatedDate;
        }

        /// <summary>
        /// 每個新成就各建立一則通知，連到成就頁
        /// </summary>
        /// <param name="userId">獲得成就的人</param>
        /// <param name="toasts">新成就</param>
        private void AddAchievements(string userId, List<Toast> toasts)
        {
            foreach (var toast in toasts ?? [])
            {
                // 獎勵可以個別設定，等級要看成就本身，不能從金額推回去
                var tier = toast.Tier switch
                {
                    "bronze" => "銅牌",
                    "silver" => "銀牌",
                    "platinum" => "白金",
                    _ => "金牌",
                };

                context.Notifications.Add(Create(
                    userId,
                    NotificationType.Achievement,
                    $"你獲得了{tier}成就「{Encode(toast.Header)}」",
                    Truncate(toast.Body),
                    $"/Identity/Profile/Achievements?id={WebUtility.UrlEncode(userId)}",
                    null));
            }
        }

        /// <summary>
        /// 建立一筆未讀通知
        /// </summary>
        private static Notification Create(string profileId, NotificationType type, string title, string excerpt, string url, string actorId) => new()
        {
            ProfileID = profileId,
            Type = type,
            Title = title,
            Excerpt = string.IsNullOrEmpty(excerpt) ? null : excerpt,
            Url = url,
            ActorID = actorId,
            CreatedDate = DateTime.Now,
            IsRead = false,
        };

        /// <summary>
        /// 標題會以 HTML 顯示（為了相容舊資料），使用者輸入的文字要先編碼
        /// </summary>
        private static string Encode(string text) => WebUtility.HtmlEncode(text ?? string.Empty);

        /// <summary>
        /// 把 HTML 內容轉成通知用的純文字摘要
        /// </summary>
        private static string ToExcerpt(string html) => Truncate((html ?? string.Empty).ToPlainTextPreview(ExcerptLength));

        /// <summary>
        /// 確保摘要不超過資料庫欄位長度
        /// </summary>
        private static string Truncate(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= Parameters.NotificationExcerptLength)
            {
                return text;
            }

            return string.Concat(text.AsSpan(0, Parameters.NotificationExcerptLength - 3), "...");
        }
    }
}
