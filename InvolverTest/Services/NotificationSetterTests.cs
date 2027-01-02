using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Common;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 通知的建立：對象、種類、觸發者，以及連到評論所在頁面的網址
    /// </summary>
    [TestFixture]
    public class NotificationSetterTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const string Reader2Id = "reader2";
        private const string Reader3Id = "reader3";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            AddUser(context, AuthorId, 1);
            AddUser(context, ReaderId, 2);
            AddUser(context, Reader2Id, 3);
            AddUser(context, Reader3Id, 4);

            context.Novels.Add(new Novel { NovelID = 1, Title = "<b>小說</b>", Introduction = "介紹介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Articles.AddRange(
                new Article { ArticleID = 1, Title = "一般文章", Content = "內容", ProfileID = AuthorId, Type = ArticleType.General },
                new Article { ArticleID = 2, Title = "我的建議", Content = "內容", ProfileID = AuthorId, Type = ArticleType.Feedback },
                new Article { ArticleID = 3, Title = "公告", Content = "內容", ProfileID = AuthorId, Type = ArticleType.Announcement });
            context.Comments.AddRange(
                new Comment { CommentID = 10, Content = "<p>小說評論</p>", NovelID = 1, ProfileID = ReaderId },
                new Comment { CommentID = 11, Content = "<p>意見回饋的評論</p>", ArticleID = 2, ProfileID = ReaderId },
                new Comment { CommentID = 12, Content = "<p>作者自己的評論</p>", ArticleID = 1, ProfileID = AuthorId },
                new Comment { CommentID = 13, Content = "<p>章節評論</p>", EpisodeID = 1, ProfileID = ReaderId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task ForCharacterAppearedAsync_WhenMarkedAgain_NotifiesOnce()
        {
            await using var context = _database.CreateContext();
            var setter = new NotificationSetter(context);

            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 1, "第一章", "嚮導");
            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 1, "第一章", "嚮導");
            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 1, "第一章", "船長");

            var titles = await context.Notifications.OrderBy(n => n.Id).Select(n => n.Title).ToListAsync();
            Assert.That(titles, Is.EqualTo(new[] { "你原創的角色〈嚮導〉在〈第一章〉出場了。", "你原創的角色〈船長〉在〈第一章〉出場了。" }));
        }

        [Test]
        public async Task ForCharacterAppearedAsync_WhenEpisodeWasRenamed_NotifiesOnce()
        {
            await using var context = _database.CreateContext();
            var setter = new NotificationSetter(context);

            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 1, "第一章", "嚮導");
            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 1, "第一章（修訂）", "嚮導");
            await setter.ForCharacterAppearedAsync(ReaderId, AuthorId, 2, "第二章", "嚮導");

            var urls = await context.Notifications.OrderBy(n => n.Id).Select(n => n.Url).ToListAsync();
            Assert.That(urls, Is.EqualTo(new[] { "/Episodes/Details?id=1", "/Episodes/Details?id=2" }));
        }

        [Test]
        public async Task ForCoreReaderAsync_WhenUnread_KeepsOneWithLatestState()
        {
            await using var context = _database.CreateContext();
            var setter = new NotificationSetter(context);

            await setter.ForCoreReaderAddedAsync(ReaderId, AuthorId, 5, "系列");
            await setter.ForCoreReaderRemovedAsync(ReaderId, 5, "系列");
            await setter.ForCoreReaderAddedAsync(ReaderId, AuthorId, 5, "系列");
            await setter.ForCoreReaderRemovedAsync(ReaderId, 5, "系列");
            await setter.ForCoreReaderAddedAsync(ReaderId, AuthorId, 6, "另一個系列");
            await setter.ForCoreReaderAddedAsync(Reader2Id, AuthorId, 5, "系列");

            var mine = await context.Notifications.Where(n => n.ProfileID == ReaderId).OrderBy(n => n.Url).ToListAsync();
            Assert.That(mine.Select(n => n.Url), Is.EqualTo(new[] { "/Series/5", "/Series/6" }));
            Assert.That(mine[0].Title, Does.Contain("名單有了調整"));
            Assert.That(mine[0].ActorID, Is.Null);
            Assert.That(await context.Notifications.CountAsync(n => n.ProfileID == Reader2Id), Is.EqualTo(1));
        }

        [Test]
        public async Task ForCoreReaderAsync_AfterRead_AddsNewNotification()
        {
            await using var context = _database.CreateContext();
            var setter = new NotificationSetter(context);
            await setter.ForCoreReaderAddedAsync(ReaderId, AuthorId, 5, "系列");
            (await context.Notifications.SingleAsync()).IsRead = true;
            await context.SaveChangesAsync();

            await setter.ForCoreReaderRemovedAsync(ReaderId, 5, "系列");

            Assert.That(await context.Notifications.Select(n => n.IsRead).ToListAsync(), Is.EquivalentTo(new[] { true, false }));
        }

        [Test]
        public async Task ForResultCitedAsync_WhenUnread_UpdatesToLatestResult()
        {
            await using var context = _database.CreateContext();
            var setter = new NotificationSetter(context);

            await setter.ForResultCitedAsync([new CitationNotice(ReaderId, "支線", "投票一", "往左")], AuthorId, 1, "第一章");
            var notified = await setter.ForResultCitedAsync([new CitationNotice(ReaderId, "支線", "投票二", "往右")], AuthorId, 1, "第一章");
            await setter.ForResultCitedAsync([new CitationNotice(ReaderId, "支線", "投票二", "往右")], AuthorId, 1, "第一章（修訂）");

            var notification = await context.Notifications.SingleAsync();
            Assert.That(notified, Is.EqualTo(1));
            Assert.That(notification.Title, Does.Contain("投票二").And.Contain("第一章（修訂）"));
        }

        [Test]
        public async Task ForCommentAsync_OnFeedback_LinksToFeedbacksPage()
        {
            await using (var context = _database.CreateContext())
            {
                var comment = await context.Comments.SingleAsync(c => c.CommentID == 11);
                await new NotificationSetter(context).ForCommentAsync(comment);
            }

            await using var verify = _database.CreateContext();
            var notification = await verify.Notifications.SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notification.ProfileID, Is.EqualTo(AuthorId));
                Assert.That(notification.ActorID, Is.EqualTo(ReaderId));
                Assert.That(notification.Type, Is.EqualTo(NotificationType.Comment));
                Assert.That(notification.Url, Is.EqualTo("/Feedbacks/Details?id=2#comment-11"));
                Assert.That(notification.Title, Is.EqualTo("評論了你的意見回饋《我的建議》"));
                Assert.That(notification.Excerpt, Is.EqualTo("意見回饋的評論"));
            });
        }

        [Test]
        public async Task ForCommentAsync_WithHtmlInWorkTitle_EncodesTitle()
        {
            await using (var context = _database.CreateContext())
            {
                var comment = await context.Comments.SingleAsync(c => c.CommentID == 10);
                await new NotificationSetter(context).ForCommentAsync(comment);
            }

            await using var verify = _database.CreateContext();
            var notification = await verify.Notifications.SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notification.Title, Is.EqualTo("評論了你的創作《&lt;b&gt;小說&lt;/b&gt;》"));
                Assert.That(notification.Url, Is.EqualTo("/Novels/Details/1#comment-10"));
            });
        }

        [Test]
        public async Task ForCommentAsync_WhenAuthorCommentsOwnWork_DoesNotNotify()
        {
            await using (var context = _database.CreateContext())
            {
                var comment = await context.Comments.SingleAsync(c => c.CommentID == 12);
                await new NotificationSetter(context).ForCommentAsync(comment);
            }

            await using var verify = _database.CreateContext();
            Assert.That(await verify.Notifications.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task ForReplyAsync_WhenEpisodeIsNotPublished_NotifiesNobody()
        {
            await using (var context = _database.CreateContext())
            {
                (await context.Episodes.SingleAsync()).PublishAt = DateTime.UtcNow.AddDays(1);
                var message = new Message { MessageID = 1, CommentID = 13, ProfileID = Reader3Id, Content = "<p>新的留言</p>" };
                context.Messages.Add(message);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForReplyAsync(message);
            }

            await using var verify = _database.CreateContext();
            Assert.That(await verify.Notifications.AnyAsync(), Is.False);
        }

        [Test]
        public async Task ForReplyAsync_NotifiesCommenterAndEarlierRepliers_WithRepliesAnchor()
        {
            await using (var context = _database.CreateContext())
            {
                // reader2 先留言，reader3 留言兩次；這次由 reader3 再留言
                context.Messages.AddRange(
                    new Message { MessageID = 1, CommentID = 13, ProfileID = Reader2Id, Content = "先留言" },
                    new Message { MessageID = 2, CommentID = 13, ProfileID = Reader3Id, Content = "我也是" });
                var message = new Message { MessageID = 3, CommentID = 13, ProfileID = Reader3Id, Content = "<p>新的留言</p>" };
                context.Messages.Add(message);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForReplyAsync(message);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.OrderBy(n => n.ProfileID).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notifications.Select(n => n.ProfileID), Is.EqualTo(new[] { ReaderId, Reader2Id }));
                Assert.That(notifications.Select(n => n.Url), Is.All.EqualTo("/Episodes/Details?id=1#comment-13-message-3"));
                Assert.That(notifications.Select(n => n.ActorID), Is.All.EqualTo(Reader3Id));
                Assert.That(notifications.Select(n => n.Type), Is.All.EqualTo(NotificationType.Reply));
                Assert.That(notifications[0].Title, Is.EqualTo("在你對章節《第一章》的評論底下留言"));
                Assert.That(notifications[1].Title, Is.EqualTo("也在章節《第一章》的一則評論底下留言"));
            });
        }

        [Test]
        public async Task ForReplyAsync_ForAnka_NotifiesCommenterOnly()
        {
            await using (var context = _database.CreateContext())
            {
                context.Messages.Add(new Message { MessageID = 1, CommentID = 13, ProfileID = Reader2Id, Content = "先提的安價", IsAnka = true });
                var message = new Message { MessageID = 2, CommentID = 13, ProfileID = Reader3Id, Content = "新的安價", IsAnka = true };
                context.Messages.Add(message);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForReplyAsync(message);
            }

            await using var verify = _database.CreateContext();
            Assert.That(await verify.Notifications.Select(n => n.ProfileID).ToListAsync(), Is.EqualTo(new[] { ReaderId }));
        }

        [Test]
        public async Task ForReplyAsync_WithFiveUnreadReplies_KeepsOneNoticePerRecipient()
        {
            // reader2 先留過言，之後 reader3 與作者輪流留了 5 則
            await ReplyAsync(1, Reader2Id);
            for (var id = 2; id <= 6; id++)
            {
                await ReplyAsync(id, id % 2 == 0 ? Reader3Id : AuthorId);
            }

            await using var verify = _database.CreateContext();
            var forCommenter = await verify.Notifications.SingleAsync(n => n.ProfileID == ReaderId);
            var forReader2 = await verify.Notifications.SingleAsync(n => n.ProfileID == Reader2Id);

            Assert.That(forCommenter.Title, Is.EqualTo("等 3 人在你對章節《第一章》的評論底下留言"));
            Assert.That(forReader2.Title, Is.EqualTo("等 2 人在章節《第一章》的一則評論底下留言"));
            foreach (var notification in new[] { forCommenter, forReader2 })
            {
                Assert.That((notification.ActorID, notification.Excerpt, notification.Url, notification.IsRead),
                    Is.EqualTo((Reader3Id, "留言6", "/Episodes/Details?id=1#comment-13-message-6", false)));
            }
        }

        [Test]
        public async Task ForReplyAsync_WhenSamePersonRepliesAgain_KeepsSinglePersonTitle()
        {
            await ReplyAsync(1, Reader3Id);
            await ReplyAsync(2, Reader3Id);

            await using var verify = _database.CreateContext();
            Assert.That((await verify.Notifications.SingleAsync()).Title, Is.EqualTo("在你對章節《第一章》的評論底下留言"));
        }

        [Test]
        public async Task ForReplyAsync_AfterRead_AddsNewNoticeAndCountsFromThere()
        {
            await ReplyAsync(1, Reader2Id);
            await ReplyAsync(2, Reader3Id);
            await using (var context = _database.CreateContext())
            {
                await context.Notifications.ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
            }

            await ReplyAsync(3, AuthorId);
            await ReplyAsync(4, Reader3Id);

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.Where(n => n.ProfileID == ReaderId).OrderBy(n => n.Id).ToListAsync();
            Assert.That(notifications.Select(n => (n.IsRead, n.Url)), Is.EqualTo(new[]
            {
                (true, "/Episodes/Details?id=1#comment-13-message-2"),
                (false, "/Episodes/Details?id=1#comment-13-message-4")
            }));
            Assert.That(notifications[1].Title, Does.StartWith("等 2 人"), "讀過的人不再算進去");
        }

        [Test]
        public async Task ForReplyAsync_WithUnreadFromBeforeMerging_RemovesExtraOnes()
        {
            await using (var context = _database.CreateContext())
            {
                foreach (var suffix in new[] { "messages", "message-2" })
                {
                    context.Notifications.Add(new Notification { ProfileID = ReaderId, Type = NotificationType.Reply, Url = $"/Episodes/Details?id=1#comment-13-{suffix}" });
                }

                // 另一則評論，以及同一則留言的按讚通知都不合併
                context.Notifications.Add(new Notification { ProfileID = ReaderId, Type = NotificationType.Reply, Url = "/Episodes/Details?id=1#comment-130-message-1" });
                context.Notifications.Add(new Notification { ProfileID = ReaderId, Type = NotificationType.ReplyAgreed, Url = "/Episodes/Details?id=1#comment-13-message-1" });
                await context.SaveChangesAsync();
            }

            await ReplyAsync(3, Reader3Id);

            await using var verify = _database.CreateContext();
            var urls = await verify.Notifications.Where(n => n.ProfileID == ReaderId).Select(n => n.Url).ToListAsync();
            Assert.That(urls, Is.EquivalentTo(new[]
            {
                "/Episodes/Details?id=1#comment-13-message-3",
                "/Episodes/Details?id=1#comment-130-message-1",
                "/Episodes/Details?id=1#comment-13-message-1"
            }));
        }

        [Test]
        public async Task ForReplyAsync_WithReadNoticeWithoutMessageId_CountsFromItsTime()
        {
            // 2027-01-01 以前的通知網址沒有留言 ID
            var readAt = new DateTime(2026, 12, 30, 12, 0, 0);
            await using (var context = _database.CreateContext())
            {
                context.Messages.Add(new Message { MessageID = 1, CommentID = 13, ProfileID = Reader2Id, Content = "讀過的留言", UpdateTime = readAt });
                context.Notifications.Add(new Notification { ProfileID = ReaderId, Type = NotificationType.Reply, Url = "/Episodes/Details?id=1#comment-13-messages", CreatedDate = readAt, IsRead = true });
                await context.SaveChangesAsync();
            }

            await ReplyAsync(2, Reader3Id);
            await ReplyAsync(3, AuthorId);

            await using var verify = _database.CreateContext();
            var unread = await verify.Notifications.SingleAsync(n => n.ProfileID == ReaderId && !n.IsRead);
            Assert.That(unread.Title, Does.StartWith("等 2 人"));
        }

        [Test]
        public async Task ForReplyAsync_WithAnkas_CountsThemForCommenterOnly()
        {
            await ReplyAsync(1, Reader2Id);
            await ReplyAsync(2, AuthorId);
            await ReplyAsync(3, Reader3Id, isAnka: true);
            await ReplyAsync(4, AuthorId);

            await using var verify = _database.CreateContext();
            var titles = await verify.Notifications.Where(n => n.ProfileID != AuthorId).ToDictionaryAsync(n => n.ProfileID, n => n.Title);
            Assert.That(titles[ReaderId], Does.StartWith("等 3 人"));
            Assert.That(titles[Reader2Id], Is.EqualTo("也在章節《第一章》的一則評論底下留言"));
        }

        /// <summary>
        /// 在章節評論底下留言並送出通知，內容是「留言」加上 ID
        /// </summary>
        /// <param name="id">留言 ID</param>
        /// <param name="profileId">留言的人</param>
        /// <param name="isAnka">是不是安價</param>
        private async Task ReplyAsync(int id, string profileId, bool isAnka = false)
        {
            await using var context = _database.CreateContext();
            var message = new Message { MessageID = id, CommentID = 13, ProfileID = profileId, Content = $"留言{id}", UpdateTime = DateTime.Now, IsAnka = isAnka };
            context.Messages.Add(message);
            await context.SaveChangesAsync();
            await new NotificationSetter(context).ForReplyAsync(message);
        }

        [Test]
        public async Task ForNovelMemberJoinedAsync_WhenSameMemberRejoins_KeepsOneUnreadNotice()
        {
            await using (var context = _database.CreateContext())
            {
                var setter = new NotificationSetter(context);
                await setter.ForNovelMemberJoinedAsync(AuthorId, ReaderId, 1, "小說");
                await setter.ForNovelMemberJoinedAsync(AuthorId, ReaderId, 1, "小說");
                await setter.ForNovelMemberJoinedAsync(AuthorId, Reader2Id, 1, "小說");
            }

            await using var verify = _database.CreateContext();
            Assert.That(await verify.Notifications.Select(n => n.ActorID).ToListAsync(), Is.EquivalentTo(new[] { ReaderId, Reader2Id }));
        }

        [Test]
        public async Task ForNovelOpenedAsync_WithMembers_NotifiesOnlyMembersWithEncodedTitle()
        {
            await using (var context = _database.CreateContext())
            {
                context.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = ReaderId, JoinedAt = DateTime.UtcNow });
                AddFollow(context, Reader2Id);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForNovelOpenedAsync(1);
            }

            await using var verify = _database.CreateContext();
            var notification = await verify.Notifications.SingleAsync();
            Assert.That(notification.ProfileID, Is.EqualTo(ReaderId));
            Assert.That(notification.Title, Does.Contain("《&lt;b&gt;小說&lt;/b&gt;》改成公開"));
        }

        [Test]
        public async Task PrivateNovelNotices_WithFormerMembers_ReachOnlyAuthorAndMembers()
        {
            // reader3 是成員；reader 與 reader2 留過言、追蹤過，但已經離開
            var deadline = DateTime.Now.AddDays(1);
            await using (var context = _database.CreateContext())
            {
                context.Novels.Single().Visibility = NovelVisibility.MembersOnly;
                context.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = Reader3Id, JoinedAt = DateTime.UtcNow });
                AddFollow(context, Reader2Id);
                AddFollow(context, Reader3Id);
                context.Messages.AddRange(
                    new Message { MessageID = 1, CommentID = 13, ProfileID = Reader2Id, Content = "先留言" },
                    new Message { MessageID = 2, CommentID = 13, ProfileID = Reader3Id, Content = "成員的留言" });
                var message = new Message { MessageID = 3, CommentID = 13, ProfileID = AuthorId, Content = "作者的留言" };
                context.Messages.Add(message);
                AddAnkaComment(context, 20, "<p>第一回合</p>", deadline);
                await context.SaveChangesAsync();
                var setter = new NotificationSetter(context);

                await setter.ForReplyAsync(message);
                await setter.ForAnkaOpenedAsync(20);
                await setter.ForCommentAgreedAsync(await context.Comments.SingleAsync(c => c.CommentID == 13), Reader3Id, []);
                await setter.ForReplyAgreedAsync(await context.Messages.SingleAsync(m => m.MessageID == 1), Reader3Id, []);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.ToListAsync();
            Assert.That(notifications.Select(n => n.ProfileID), Is.All.EqualTo(Reader3Id));
            Assert.That(notifications.Select(n => n.Type), Is.EquivalentTo(new[] { NotificationType.Reply, NotificationType.AnkaOpened }));
        }

        [Test]
        public async Task ForReplyAgreedAsync_OnNovelComment_LinksToNovelPage()
        {
            // 舊版固定連到 /Episodes/Details，評論在小說頁時會 404
            await using (var context = _database.CreateContext())
            {
                var message = new Message { MessageID = 1, CommentID = 10, ProfileID = Reader2Id, Content = "留言" };
                context.Messages.Add(message);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForReplyAgreedAsync(message, ReaderId, []);
            }

            await using var verify = _database.CreateContext();
            var notification = await verify.Notifications.SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notification.ProfileID, Is.EqualTo(Reader2Id));
                Assert.That(notification.Type, Is.EqualTo(NotificationType.ReplyAgreed));
                Assert.That(notification.Url, Is.EqualTo("/Novels/Details/1#comment-10-message-1"));
            });
        }

        [Test]
        public async Task ForCommentAgreedAsync_WhenUnreadExists_SkipsDuplicateButKeepsAchievements()
        {
            await using (var context = _database.CreateContext())
            {
                var setter = new NotificationSetter(context);
                var comment = await context.Comments.SingleAsync(c => c.CommentID == 10);

                await setter.ForCommentAgreedAsync(comment, AuthorId, []);
                await setter.ForCommentAgreedAsync(comment, Reader2Id,
                    [new Toast { Header = "受歡迎", Body = "被讚 10 次", Award = Parameters.SilverBadgeAward, Tier = "silver" }]);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.OrderBy(n => n.Id).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notifications.Select(n => n.Type), Is.EqualTo(new[] { NotificationType.CommentAgreed, NotificationType.Achievement }));
                Assert.That(notifications[0].ActorID, Is.EqualTo(AuthorId));
                Assert.That(notifications[1].Title, Is.EqualTo("你獲得了銀牌成就「受歡迎」"));
                Assert.That(notifications[1].Url, Is.EqualTo("/Identity/Profile/Achievements?id=reader"));
            });
        }

        [Test]
        public async Task ForFeedbackAcceptAsync_LinksToFeedbackWithoutActor()
        {
            await using (var context = _database.CreateContext())
            {
                await new NotificationSetter(context).ForFeedbackAcceptAsync(2, "我的建議", AuthorId, []);
            }

            await using var verify = _database.CreateContext();
            var notification = await verify.Notifications.SingleAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notification.Type, Is.EqualTo(NotificationType.FeedbackAccepted));
                Assert.That(notification.ActorID, Is.Null);
                Assert.That(notification.Url, Is.EqualTo("/Feedbacks/Details?id=2"));
            });
        }

        [Test]
        public async Task ForAnkaOpenedAsync_WithFollowersAndParticipants_NotifiesEachOnceExceptAuthor()
        {
            var deadline = new DateTime(2026, 12, 27, 21, 40, 0);
            await using (var context = _database.CreateContext())
            {
                // reader 有追蹤也提過安價；reader2 只提過安價；reader3 只留過一般留言；作者追蹤自己的作品
                AddFollow(context, ReaderId);
                AddFollow(context, AuthorId);
                AddAnkaComment(context, 20, "<p>第一回合</p>", deadline.AddDays(-1));
                context.Messages.AddRange(
                    new Message { CommentID = 20, ProfileID = ReaderId, Content = "往北走", IsAnka = true },
                    new Message { CommentID = 20, ProfileID = Reader2Id, Content = "往南走", IsAnka = true },
                    new Message { CommentID = 20, ProfileID = Reader3Id, Content = "好緊張" },
                    new Message { CommentID = 20, ProfileID = null, Content = "已刪除的帳號", IsAnka = true });
                AddAnkaComment(context, 21, "<p>第二回合：要不要開門？</p>", deadline);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForAnkaOpenedAsync(21);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notifications.Select(n => n.ProfileID), Is.EquivalentTo(new[] { ReaderId, Reader2Id }));
                Assert.That(notifications.Select(n => n.Type), Has.All.EqualTo(NotificationType.AnkaOpened));
                Assert.That(notifications.Select(n => n.ActorID), Has.All.EqualTo(AuthorId));
                Assert.That(notifications[0].Title, Is.EqualTo($"在《&lt;b&gt;小說&lt;/b&gt;》〈第一章〉開放安價，{deadline:MM/dd HH:mm} 截止"));
                Assert.That(notifications[0].Excerpt, Is.EqualTo("第二回合：要不要開門？"));
                Assert.That(notifications[0].Url, Is.EqualTo("/Episodes/Details?id=1#comment-21"));
            });
        }

        [Test]
        public async Task ForAnkaOpenedAsync_ThreeTimesInOneEpisode_KeepsOneUnreadWithLatestContent()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                AddFollow(context, Reader2Id);
                await context.SaveChangesAsync();
            }

            await OpenAnkaAsync(20, "<p>第一回合</p>");
            await using (var context = _database.CreateContext())
            {
                // reader2 看過第一則；把建立時間調早，確認更新時會移到最前面
                await context.Notifications.ExecuteUpdateAsync(s => s.SetProperty(n => n.CreatedDate, DateTime.Now.AddDays(-1)));
                await context.Notifications.Where(n => n.ProfileID == Reader2Id).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
            }
            await OpenAnkaAsync(21, "<p>第二回合</p>");
            await OpenAnkaAsync(22, "<p>第三回合</p>");

            await using var verify = _database.CreateContext();
            var unread = await verify.Notifications.SingleAsync(n => n.ProfileID == ReaderId);
            var reader2 = await verify.Notifications.Where(n => n.ProfileID == Reader2Id).OrderBy(n => n.Id).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(unread.Excerpt, Is.EqualTo("第三回合"));
                Assert.That(unread.Url, Is.EqualTo("/Episodes/Details?id=1#comment-22"));
                Assert.That(unread.CreatedDate, Is.GreaterThan(DateTime.Now.AddMinutes(-5)));
                Assert.That(reader2.Select(n => (n.IsRead, n.Excerpt)), Is.EqualTo(new[] { (true, "第一回合"), (false, "第三回合") }));
            });
        }

        [Test]
        public async Task ForAnkaOpenedAsync_WithUnreadOfAnotherEpisode_AddsNewNotification()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                // 章節編號的開頭和章節 1 相同
                context.Episodes.Add(new Episode { EpisodeID = 12, Title = "第十二章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
                await context.SaveChangesAsync();
            }

            await OpenAnkaAsync(20, "<p>第十二章的安價</p>", episodeId: 12);
            await OpenAnkaAsync(21, "<p>第一章的安價</p>");

            await using var verify = _database.CreateContext();
            var excerpts = await verify.Notifications.OrderBy(n => n.Id).Select(n => n.Excerpt).ToListAsync();
            Assert.That(excerpts, Is.EqualTo(new[] { "第十二章的安價", "第一章的安價" }));
        }

        [Test]
        public async Task ForAnkaOpenedAsync_BeforeNewEpisodeNoticeIsSent_SkipsOnlyFirstAnka()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                (await context.Episodes.SingleAsync()).PublishAt = DateTime.UtcNow.AddMinutes(-1);
                await context.SaveChangesAsync();
            }

            await OpenAnkaAsync(20, "<p>第一回合</p>");
            int afterFirst = await CountNotificationsAsync();
            await OpenAnkaAsync(21, "<p>第二回合</p>");

            Assert.That((afterFirst, await CountNotificationsAsync()), Is.EqualTo((0, 1)));
        }

        [TestCase(-60, -50, false, 1, TestName = "ForAnkaOpenedAsync_AfterNewEpisodeNoticeIsSent_Notifies")]
        [TestCase(-60 * 24 * 4, null, false, 1, TestName = "ForAnkaOpenedAsync_EpisodeTooOldForNewEpisodeNotice_Notifies")]
        [TestCase(60, null, false, 0, TestName = "ForAnkaOpenedAsync_ScheduledEpisode_DoesNotNotify")]
        [TestCase(-60, -50, true, 0, TestName = "ForAnkaOpenedAsync_BlockedNovel_DoesNotNotify")]
        public async Task ForAnkaOpenedAsync_FirstAnka_DependsOnEpisodeState(int publishMinutes, int? notifiedMinutes, bool isBlocked, int expected)
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                var episode = await context.Episodes.Include(e => e.Novel).SingleAsync();
                episode.PublishAt = DateTime.UtcNow.AddMinutes(publishMinutes);
                episode.NotifiedAt = notifiedMinutes is int minutes ? DateTime.UtcNow.AddMinutes(minutes) : null;
                episode.Novel!.Block = isBlocked;
                await context.SaveChangesAsync();
            }

            await OpenAnkaAsync(20, "<p>第一回合</p>");

            Assert.That(await CountNotificationsAsync(), Is.EqualTo(expected));
        }

        [Test]
        public async Task ForVotingOpenedAsync_WithFollowersAndParticipants_NotifiesEachOnceExceptAuthor()
        {
            var deadline = new DateTime(2026, 12, 27, 21, 40, 0);
            await using (var context = _database.CreateContext())
            {
                // reader 有追蹤；reader2 在前一回合提過安價；reader3 投過這一章的投票；作者自己也投過票
                AddFollow(context, ReaderId);
                AddAnkaComment(context, 20, "<p>第一回合</p>", deadline.AddDays(-1));
                context.Messages.Add(new Message { CommentID = 20, ProfileID = Reader2Id, Content = "往南走", IsAnka = true });
                AddVotingComment(context, 21, "<p>第二回合</p>", "要不要開門", deadline.AddHours(-1), Reader3Id, AuthorId);
                AddVotingComment(context, 22, "<p>第三回合：門開了</p>", "先救<b>誰</b>", deadline);
                await context.SaveChangesAsync();

                await new NotificationSetter(context).ForVotingOpenedAsync(22);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(notifications.Select(n => n.ProfileID), Is.EquivalentTo(new[] { ReaderId, Reader2Id, Reader3Id }));
                Assert.That(notifications.Select(n => n.Type), Has.All.EqualTo(NotificationType.VotingOpened));
                Assert.That(notifications[0].Title, Is.EqualTo($"在《&lt;b&gt;小說&lt;/b&gt;》〈第一章〉開放投票「先救&lt;b&gt;誰&lt;/b&gt;」，{deadline:MM/dd HH:mm} 截止"));
                Assert.That(notifications[0].Excerpt, Is.EqualTo("第三回合：門開了"));
                Assert.That(notifications[0].Url, Is.EqualTo("/Episodes/Details?id=1#voting-220"));
            });
        }

        [Test]
        public async Task ForVotingOpenedAsync_WithUnreadAnkaNotice_ReplacesItWithLatestRound()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                await context.SaveChangesAsync();
            }

            await OpenAnkaAsync(20, "<p>第一回合</p>");
            await OpenVotingAsync(21, "<p>第二回合</p>");
            await using (var context = _database.CreateContext())
            {
                var unread = await context.Notifications.SingleAsync();
                Assert.That((unread.Type, unread.Url, unread.Excerpt), Is.EqualTo((NotificationType.VotingOpened, "/Episodes/Details?id=1#voting-210", "第二回合")));
            }

            await OpenAnkaAsync(22, "<p>第三回合</p>");
            await using var verify = _database.CreateContext();
            var latest = await verify.Notifications.SingleAsync();
            Assert.That((latest.Type, latest.Url, latest.Excerpt), Is.EqualTo((NotificationType.AnkaOpened, "/Episodes/Details?id=1#comment-22", "第三回合")));
        }

        [Test]
        public async Task ForVotingOpenedAsync_BeforeNewEpisodeNoticeIsSent_SkipsOnlyFirstRound()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                (await context.Episodes.SingleAsync()).PublishAt = DateTime.UtcNow.AddMinutes(-1);
                await context.SaveChangesAsync();
            }

            await OpenVotingAsync(20, "<p>第一回合</p>");
            int afterFirst = await CountNotificationsAsync();
            await OpenAnkaAsync(21, "<p>第二回合</p>");

            Assert.That((afterFirst, await CountNotificationsAsync()), Is.EqualTo((0, 1)));
        }

        [Test]
        public async Task ForVotingOpenedAsync_OnCommentWithoutVoting_DoesNotNotify()
        {
            await using var context = _database.CreateContext();
            AddFollow(context, ReaderId);
            AddAnkaComment(context, 20, "<p>第一回合</p>", DateTime.Now.AddMinutes(10));
            await context.SaveChangesAsync();

            await new NotificationSetter(context).ForVotingOpenedAsync(20);

            Assert.That(await CountNotificationsAsync(), Is.Zero);
        }

        [Test]
        public async Task ForAnkaDeadlineChangedAsync_WithReadAndUnread_UpdatesOnlyUnreadTitle()
        {
            await using (var context = _database.CreateContext())
            {
                AddFollow(context, ReaderId);
                AddFollow(context, Reader2Id);
                await context.SaveChangesAsync();
            }
            await OpenAnkaAsync(20, "<p>第一回合</p>");

            var extended = new DateTime(2030, 1, 2, 3, 4, 0);
            await using (var context = _database.CreateContext())
            {
                await context.Notifications.Where(n => n.ProfileID == Reader2Id).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
                await context.Comments.Where(c => c.CommentID == 20).ExecuteUpdateAsync(s => s.SetProperty(c => c.AnkaDeadline, extended));
                await new NotificationSetter(context).ForAnkaDeadlineChangedAsync(20);
            }

            await using var verify = _database.CreateContext();
            var notifications = await verify.Notifications.ToListAsync();
            var expected = $"{extended:MM/dd HH:mm} 截止";
            Assert.Multiple(() =>
            {
                Assert.That(notifications, Has.Count.EqualTo(2));
                Assert.That(notifications.Single(n => n.ProfileID == ReaderId).Title, Does.EndWith(expected));
                Assert.That(notifications.Single(n => n.ProfileID == Reader2Id).Title, Does.Not.EndWith(expected));
            });
        }

        /// <summary>
        /// 新增追蹤測試作品的會員
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="followerId">追蹤者</param>
        private static void AddFollow(ApplicationDbContext context, string followerId)
            => context.Follows.Add(new Follow { FollowerID = followerId, NovelID = 1 });

        /// <summary>
        /// 新增作者在章節開放安價的評論
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="commentId">評論 ID</param>
        /// <param name="content">評論內容（HTML）</param>
        /// <param name="deadline">截止時間</param>
        /// <param name="episodeId">章節 ID</param>
        private static void AddAnkaComment(ApplicationDbContext context, int commentId, string content, DateTime deadline, int episodeId = 1)
            => context.Comments.Add(new Comment { CommentID = commentId, Content = content, EpisodeID = episodeId, ProfileID = AuthorId, AnkaDeadline = deadline });

        /// <summary>
        /// 作者開放一個安價並發出通知
        /// </summary>
        /// <param name="commentId">評論 ID</param>
        /// <param name="content">評論內容（HTML）</param>
        /// <param name="episodeId">章節 ID</param>
        private async Task OpenAnkaAsync(int commentId, string content, int episodeId = 1)
        {
            await using var context = _database.CreateContext();
            AddAnkaComment(context, commentId, content, DateTime.Now.AddMinutes(10), episodeId);
            await context.SaveChangesAsync();
            await new NotificationSetter(context).ForAnkaOpenedAsync(commentId);
        }

        /// <summary>
        /// 新增作者在章節的評論，裡面有一場投票；投票 ID 是評論 ID 的 10 倍
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="commentId">評論 ID</param>
        /// <param name="content">評論內容（HTML）</param>
        /// <param name="title">投票標題</param>
        /// <param name="deadline">截止時間</param>
        /// <param name="voterIds">投過票的人</param>
        private static void AddVotingComment(ApplicationDbContext context, int commentId, string content, string title, DateTime deadline, params string[] voterIds)
            => context.Comments.Add(new Comment
            {
                CommentID = commentId,
                Content = content,
                EpisodeID = 1,
                ProfileID = AuthorId,
                Voting = new Voting
                {
                    VotingID = commentId * 10,
                    Title = title,
                    EpisodeID = 1,
                    OwnerID = AuthorId,
                    Limit = LimitType.Time,
                    DeadLine = deadline,
                    NormalOptions = [new NormalOption { Content = "選項", Votes = voterIds.Select(id => new Vote { OwnerID = id, Value = 0 }).ToList() }],
                },
            });

        /// <summary>
        /// 作者在評論裡新增一場投票並發出通知
        /// </summary>
        /// <param name="commentId">評論 ID</param>
        /// <param name="content">評論內容（HTML）</param>
        private async Task OpenVotingAsync(int commentId, string content)
        {
            await using var context = _database.CreateContext();
            AddVotingComment(context, commentId, content, "往哪走", DateTime.Now.AddMinutes(10));
            await context.SaveChangesAsync();
            await new NotificationSetter(context).ForVotingOpenedAsync(commentId);
        }

        /// <summary>
        /// 目前的通知數
        /// </summary>
        private async Task<int> CountNotificationsAsync()
        {
            await using var verify = _database.CreateContext();
            return await verify.Notifications.CountAsync();
        }

        private static void AddUser(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id, Email = $"{id}@example.com" });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }
    }
}
