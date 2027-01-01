using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Models.ViewModels.Api;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// AnkaService 的測試（Issue #403）：開放安價的權限、讀者每人一則、截止後鎖住、過濾與抽選
    /// </summary>
    [TestFixture]
    public class AnkaServiceTests
    {
        private const string AuthorId = "author";
        private const string ReaderA = "reader-a";
        private const string ReaderB = "reader-b";
        private const string ReaderC = "reader-c";
        private const int EpisodeId = 1;

        /// <summary>
        /// 測試的「現在」：2026/12/20 12:00（台灣時間）
        /// </summary>
        private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            int seqNo = 1;
            foreach (var id in new[] { AuthorId, ReaderA, ReaderB, ReaderC })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id, Email = $"{id}@example.test" });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }
            context.Novels.Add(new Novel { NovelID = 1, Title = "測試創作", Introduction = "介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = EpisodeId, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task OpenAsync_ByAuthorOnOwnEpisodeComment_SetsDeadline()
        {
            int commentId = await AddCommentAsync(AuthorId, deadline: null);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddDays(1));

            Assert.That(result.Succeeded, Is.True);
            Assert.That(await GetDeadlineAsync(commentId), Is.EqualTo(Now.AddDays(1)));
        }

        [Test]
        public async Task OpenAsync_OnReaderComment_ReturnsForbidden()
        {
            int commentId = await AddCommentAsync(ReaderA, deadline: null);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).OpenAsync(commentId, ReaderA, Now.AddDays(1));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Forbidden));
            Assert.That(await GetDeadlineAsync(commentId), Is.Null);
        }

        [Test]
        public async Task OpenAsync_WithPastDeadline_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, deadline: null);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddMinutes(-1));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task OpenAsync_AfterDeadlinePassed_ReturnsConflictAndKeepsDeadline()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddHours(-1));
            await using var context = _database.CreateContext();

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddDays(1));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            Assert.That(await GetDeadlineAsync(commentId), Is.EqualTo(Now.AddHours(-1)));
        }

        [Test]
        public async Task OpenAsync_OnCommentWithVoting_ReturnsConflictAndKeepsItClosed()
        {
            int commentId = await AddCommentAsync(AuthorId, deadline: null);
            await using (var setup = _database.CreateContext())
            {
                setup.Votings.Add(new Voting { Title = "接下來呢", EpisodeID = EpisodeId, CommentID = commentId, OwnerID = AuthorId });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddDays(1));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            Assert.That(await GetDeadlineAsync(commentId), Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OpenAsync_WhenClosedMeanwhile_ReturnsConflictAndKeepsDeadline(bool isDrawn)
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await using var context = _database.CreateContextWithChangeBeforeTransaction(other =>
            {
                var comment = other.Comments.Single();
                comment.AnkaDeadline = Now;
                comment.AnkaDrawnAt = isDrawn ? Now : null;
            });

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddDays(2));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            Assert.That(await GetDeadlineAsync(commentId), Is.EqualTo(Now));
        }

        [Test]
        public async Task OpenAsync_WhenCommentDeletedMeanwhile_ReturnsNotFound()
        {
            int commentId = await AddCommentAsync(AuthorId, deadline: null);
            await using var context = _database.CreateContextWithChangeBeforeTransaction(other => other.Comments.ExecuteDelete());

            var result = await CreateService(context).OpenAsync(commentId, AuthorId, Now.AddDays(1));

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.NotFound));
        }

        [Test]
        public async Task CloseAsync_WhileOpen_SetsDeadlineToNow()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CloseAsync(commentId, AuthorId);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(await GetDeadlineAsync(commentId), Is.EqualTo(Now));
        }

        [Test]
        public async Task CanSubmitAsync_WhileOpen_ReturnsOk()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CanSubmitAsync(commentId, ReaderA);

            Assert.That(result.Succeeded, Is.True);
        }

        [Test]
        public async Task CanSubmitAsync_WhenReaderAlreadySubmitted_ReturnsConflict()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CanSubmitAsync(commentId, ReaderA);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
        }

        [Test]
        public async Task CanSubmitAsync_AfterDeadline_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, Now);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CanSubmitAsync(commentId, ReaderA);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task CanSubmitAsync_ByAuthor_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CanSubmitAsync(commentId, AuthorId);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task CanSubmitAsync_OnCommentWithoutAnka_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, deadline: null);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).CanSubmitAsync(commentId, ReaderA);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task SaveChanges_SecondAnkaBySameReader_ThrowsDbUpdateException()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await AddAnkaAsync(commentId, ReaderA, "往北走");

            await Assert.ThrowsAsync<DbUpdateException>(() => AddAnkaAsync(commentId, ReaderA, "往南走"));
        }

        [Test]
        public async Task SaveChanges_AnkasOfDeletedAccounts_AreAllowed()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await AddAnkaAsync(commentId, null, "往北走");

            await Assert.DoesNotThrowAsync(() => AddAnkaAsync(commentId, null, "往南走"));
        }

        [Test]
        public async Task IsMessageLockedAsync_AnkaAfterDeadline_ReturnsTrue()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();
            var message = await context.Messages.SingleAsync(m => m.MessageID == messageId);

            Assert.That(await CreateService(context).IsMessageLockedAsync(message), Is.True);
        }

        [Test]
        public async Task IsMessageLockedAsync_AnkaBeforeDeadline_ReturnsFalse()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();
            var message = await context.Messages.SingleAsync(m => m.MessageID == messageId);

            Assert.That(await CreateService(context).IsMessageLockedAsync(message), Is.False);
        }

        [Test]
        public async Task IsMessageLockedAsync_OrdinaryReplyAfterDeadline_ReturnsFalse()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            await using var context = _database.CreateContext();
            var message = new Message { CommentID = commentId, ProfileID = ReaderA, Content = "閒聊", IsAnka = false };

            Assert.That(await CreateService(context).IsMessageLockedAsync(message), Is.False);
        }

        [Test]
        public async Task DrawAsync_BeforeDeadline_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(messageId)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task DrawAsync_ByReader_ReturnsForbidden()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, ReaderA, [Adopt(messageId)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Forbidden));
        }

        [Test]
        public async Task DrawAsync_WithAdoptedAnkas_DrawsOneAdoptedAndSavesReasons()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "炸掉城門");
            int third = await AddAnkaAsync(commentId, ReaderC, "往南走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId,
                [Adopt(first), new AnkaReviewDto { MessageId = second, Adopted = false, Note = "  違反守則  " }, Adopt(third)]);

            Assert.That(result.Succeeded, Is.True);
            await using var check = _database.CreateContext();
            var ankas = await check.Messages.Where(m => m.CommentID == commentId).OrderBy(m => m.MessageID).ToListAsync();
            Assert.That(ankas.Select(m => m.IsAnkaAdopted), Is.EqualTo(new bool?[] { true, false, true }));
            Assert.That(ankas[1].AnkaReviewNote, Is.EqualTo("違反守則"));
            Assert.That(ankas.Count(m => m.IsAnkaDrawn), Is.EqualTo(1));
            Assert.That(ankas[1].IsAnkaDrawn, Is.False);
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.EqualTo(Now));
        }

        [Test]
        public async Task DrawAsync_WithNotes_SavesTrimmedNotesAndListsAdoptedOnes()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "炸掉城門");
            int third = await AddAnkaAsync(commentId, ReaderC, "往南走");
            await using var context = _database.CreateContext();

            await CreateService(context).DrawAsync(commentId, AuthorId,
            [
                new AnkaReviewDto { MessageId = first, Adopted = true, Note = "  用觀察 3  " },
                new AnkaReviewDto { MessageId = second, Adopted = false, Note = "違反守則" },
                new AnkaReviewDto { MessageId = third, Adopted = true, Note = "  " }
            ]);

            await using var check = _database.CreateContext();
            var notes = await check.Messages.OrderBy(m => m.MessageID).Select(m => m.AnkaReviewNote).ToListAsync();
            Assert.That(notes, Is.EqualTo(new[] { "用觀察 3", "違反守則", null }));
            var comment = await check.Comments.SingleAsync();
            var summary = (await CreateService(check).GetSummariesAsync([comment], null))[commentId];
            Assert.That(summary.Entries.Select(e => e.Note), Is.EqualTo(new[] { "用觀察 3", null }));
        }

        [Test]
        public async Task DrawAsync_WithTooLongNote_ReturnsInvalidAndDoesNotDraw()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int anka = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId,
                [new AnkaReviewDto { MessageId = anka, Adopted = true, Note = new string('字', 101) }]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.Null);
        }

        [Test]
        public async Task DrawAsync_WithUnlistedAnka_ReturnsConflictAndDoesNotDraw()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await AddAnkaAsync(commentId, ReaderB, "往南走");
            await using var context = _database.CreateContext();

            // 畫面只載入了一部分的安價就送出：不能把沒載入的當成不採用
            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(first)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.Null);
            Assert.That(await check.Messages.AnyAsync(m => m.IsAnkaDrawn || m.IsAnkaAdopted != null), Is.False);
        }

        [Test]
        public async Task DrawAsync_Twice_ReturnsConflictAndKeepsResult()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "往南走");
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(first), new AnkaReviewDto { MessageId = second, Adopted = false }]);
            }
            await using var again = _database.CreateContext();

            var result = await CreateService(again).DrawAsync(commentId, AuthorId, [Adopt(second)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync(m => m.MessageID == first)).IsAnkaDrawn, Is.True);
            Assert.That((await check.Messages.SingleAsync(m => m.MessageID == second)).IsAnkaAdopted, Is.False);
        }

        [Test]
        public async Task DrawAsync_WhenExtendedMeanwhile_ReturnsInvalidAndDoesNotDraw()
        {
            int commentId = await AddCommentAsync(AuthorId, Now);
            int anka = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContextWithChangeBeforeTransaction(
                other => other.Comments.Single().AnkaDeadline = Now.AddDays(1));

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(anka)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.Null);
            Assert.That((await check.Messages.SingleAsync()).IsAnkaAdopted, Is.Null);
        }

        [Test]
        public async Task DrawAsync_WhenDrawnMeanwhile_ReturnsConflictAndKeepsResult()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "往南走");
            await using var context = _database.CreateContextWithChangeBeforeTransaction(other =>
            {
                other.Comments.Single().AnkaDrawnAt = Now.AddSeconds(-1);
                var drawn = other.Messages.Single(m => m.MessageID == first);
                drawn.IsAnkaAdopted = true;
                drawn.IsAnkaDrawn = true;
            });

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(second)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync(m => m.IsAnkaDrawn)).MessageID, Is.EqualTo(first));
        }

        [Test]
        public async Task DrawAsync_WhenAnkaAddedMeanwhile_ReturnsConflictAndDoesNotDraw()
        {
            int commentId = await AddCommentAsync(AuthorId, Now);
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContextWithChangeBeforeTransaction(other =>
                other.Messages.Add(new Message { CommentID = commentId, ProfileID = ReaderB, Content = "往南走", IsAnka = true, UpdateTime = Now }));

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(first)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Conflict));
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.Null);
        }

        [Test]
        public async Task DrawAsync_AdoptingBlockedAnka_ReturnsInvalidAndSavesNothing()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "違規內容", isBlocked: true);
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(messageId)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
            await using var check = _database.CreateContext();
            Assert.That((await check.Comments.SingleAsync()).AnkaDrawnAt, Is.Null);
        }

        [Test]
        public async Task DrawAsync_WithNoneAdopted_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int messageId = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [new AnkaReviewDto { MessageId = messageId, Adopted = false }]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task DrawAsync_WithMessageOfAnotherComment_ReturnsInvalid()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int otherCommentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            await AddAnkaAsync(commentId, ReaderA, "往北走");
            int otherMessageId = await AddAnkaAsync(otherCommentId, ReaderB, "往南走");
            await using var context = _database.CreateContext();

            var result = await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(otherMessageId)]);

            Assert.That(result.Outcome, Is.EqualTo(AnkaOutcome.Invalid));
        }

        [Test]
        public async Task GetSummariesAsync_BeforeDraw_ShowsCountOnly()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();
            var comment = await context.Comments.SingleAsync();

            var summary = (await CreateService(context).GetSummariesAsync([comment], ReaderA))[commentId];

            Assert.That(summary.IsOpen, Is.True);
            Assert.That(summary.Count, Is.EqualTo(1));
            Assert.That(summary.HasCurrentUserAnka, Is.True);
            Assert.That(summary.CanManage, Is.False);
            Assert.That(summary.Entries, Is.Empty);
        }

        [Test]
        public async Task GetSummariesAsync_WithSeveralComments_CountsEachCommentSeparately()
        {
            int busy = await AddCommentAsync(AuthorId, Now.AddDays(1));
            int empty = await AddCommentAsync(AuthorId, Now.AddDays(1));
            await AddAnkaAsync(busy, ReaderA, "往北走");
            await AddAnkaAsync(busy, ReaderB, "往南走", isBlocked: true);
            await AddAnkaAsync(busy, null, "帳號已刪除");
            await using (var setup = _database.CreateContext())
            {
                setup.Messages.Add(new Message { CommentID = busy, ProfileID = ReaderC, Content = "一般留言", UpdateTime = Now });
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContext();
            var comments = await context.Comments.ToListAsync();

            var reader = await CreateService(context).GetSummariesAsync(comments, ReaderB);
            var other = await CreateService(context).GetSummariesAsync(comments, ReaderC);
            var anonymous = await CreateService(context).GetSummariesAsync(comments, null);

            Assert.Multiple(() =>
            {
                Assert.That((reader[busy].Count, reader[busy].HasCurrentUserAnka), Is.EqualTo((3, true)));
                Assert.That((reader[empty].Count, reader[empty].HasCurrentUserAnka), Is.EqualTo((0, false)));
                Assert.That(other[busy].HasCurrentUserAnka, Is.False);
                Assert.That((anonymous[busy].Count, anonymous[busy].HasCurrentUserAnka), Is.EqualTo((3, false)));
            });
        }

        [Test]
        public async Task GetSummariesAsync_WithSeveralDrawnComments_NumbersEachCommentFromOne()
        {
            int first = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int second = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int firstA = await AddAnkaAsync(first, ReaderA, "往北走");
            int secondA = await AddAnkaAsync(second, ReaderA, "往東走");
            int secondRejected = await AddAnkaAsync(second, ReaderB, "往西走");
            int secondDeleted = await AddAnkaAsync(second, null, "往南走");
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).DrawAsync(first, AuthorId, [Adopt(firstA)]);
                await CreateService(context).DrawAsync(second, AuthorId,
                    [Adopt(secondA), new AnkaReviewDto { MessageId = secondRejected, Adopted = false }, Adopt(secondDeleted)]);
            }
            await using var check = _database.CreateContext();
            var comments = await check.Comments.ToListAsync();

            var summaries = await CreateService(check).GetSummariesAsync(comments, null);

            Assert.Multiple(() =>
            {
                Assert.That(summaries[first].Entries.Select(e => (e.Number, e.MessageId)), Is.EqualTo(new[] { (1, firstA) }));
                Assert.That(summaries[first].RejectedCount, Is.Zero);
                Assert.That(summaries[second].Entries.Select(e => (e.Number, e.MessageId)), Is.EqualTo(new[] { (1, secondA), (2, secondDeleted) }));
                Assert.That(summaries[second].Entries[1].UserName, Is.Null);
                Assert.That((summaries[second].Count, summaries[second].Sides, summaries[second].RejectedCount), Is.EqualTo((3, 2, 1)));
            });
        }

        [Test]
        public async Task GetSummariesAsync_WhileOpen_ReturnsRemainingMillisecondsRoundedUp()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddSeconds(90).AddTicks(1));
            await using var context = _database.CreateContext();
            var comment = await context.Comments.SingleAsync();

            var summary = (await CreateService(context).GetSummariesAsync([comment], null))[commentId];

            Assert.That(summary.IsOpen, Is.True);
            Assert.That(summary.RemainingMilliseconds, Is.EqualTo(90_001));
        }

        [TestCase(0)]
        [TestCase(-90)]
        public async Task GetSummariesAsync_AtOrAfterDeadline_ReturnsClosedWithZeroRemaining(int secondsFromNow)
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddSeconds(secondsFromNow));
            await using var context = _database.CreateContext();
            var comment = await context.Comments.SingleAsync();

            var summary = (await CreateService(context).GetSummariesAsync([comment], null))[commentId];

            Assert.That(summary.IsOpen, Is.False);
            Assert.That(summary.RemainingMilliseconds, Is.Zero);
        }

        [Test]
        public async Task GetSummariesAsync_AfterDraw_ListsAdoptedByOrderWithDrawnNumber()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "炸掉城門");
            int third = await AddAnkaAsync(commentId, ReaderC, "往南走");
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).DrawAsync(commentId, AuthorId,
                    [Adopt(first), new AnkaReviewDto { MessageId = second, Adopted = false }, Adopt(third)]);
            }
            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();

            var summary = (await CreateService(check).GetSummariesAsync([comment], null))[commentId];

            Assert.That(summary.IsDrawn, Is.True);
            Assert.That(summary.Sides, Is.EqualTo(2));
            Assert.That(summary.RejectedCount, Is.EqualTo(1));
            Assert.That(summary.Entries.Select(e => (e.Number, e.MessageId)), Is.EqualTo(new[] { (1, first), (2, third) }));
            Assert.That(summary.DrawnNumber, Is.EqualTo(summary.Entries.Single(e => e.IsDrawn).Number));
        }

        [Test]
        public async Task GetSummariesAsync_AnkaBlockedAfterDraw_HidesContentButKeepsNumber()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int first = await AddAnkaAsync(commentId, ReaderA, "往北走");
            int second = await AddAnkaAsync(commentId, ReaderB, "往南走");
            await using (var context = _database.CreateContext())
            {
                await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(first), Adopt(second)]);
                var blocked = await context.Messages.SingleAsync(m => m.MessageID == first);
                blocked.Block = true;
                await context.SaveChangesAsync();
            }
            await using var check = _database.CreateContext();
            var comment = await check.Comments.SingleAsync();

            var summary = (await CreateService(check).GetSummariesAsync([comment], null))[commentId];

            var entry = summary.Entries.Single(e => e.MessageId == first);
            Assert.That(entry.Number, Is.EqualTo(1));
            Assert.That(entry.IsBlocked, Is.True);
            Assert.That(entry.Content, Is.Null);
            Assert.That(summary.Sides, Is.EqualTo(2));
        }

        [Test]
        public async Task GetEpisodeAnkasAsync_WithSeveralAnkas_ListsUnblockedInCommentOrder()
        {
            int closed = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int plain = await AddCommentAsync(AuthorId, deadline: null);
            int open = await AddCommentAsync(AuthorId, Now.AddMinutes(10));
            int blocked = await AddCommentAsync(AuthorId, Now.AddMinutes(10));
            await AddAnkaAsync(open, ReaderA, "往北走");
            await AddAnkaAsync(open, ReaderB, "往南走");
            await using (var setup = _database.CreateContext())
            {
                (await setup.Comments.SingleAsync(c => c.CommentID == blocked)).Block = true;
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContext();

            var ankas = (await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(ReaderA)))!.Ankas;

            Assert.That(ankas.Select(a => a.CommentId), Is.EqualTo(new[] { closed, open }));
            Assert.That(ankas.Select(a => a.CommentId), Has.None.EqualTo(plain));
            Assert.That(ankas.Select(a => (a.IsOpen, a.RemainingMilliseconds, a.Count, a.HasCurrentUserAnka)),
                Is.EqualTo(new (bool, long, int, bool?)[] { (false, 0, 0, false), (true, 600_000, 2, true) }));
            Assert.That(ankas[0].Preview, Is.EqualTo("安價"));
        }

        [Test]
        public async Task GetEpisodeAnkasAsync_WithResultAfterLastAnka_ReturnsLatestUnblockedAuthorComment()
        {
            await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int result = await AddCommentAsync(AuthorId, deadline: null);
            int blocked = await AddCommentAsync(AuthorId, deadline: null);
            await AddCommentAsync(ReaderA, deadline: null);
            await using (var setup = _database.CreateContext())
            {
                (await setup.Comments.SingleAsync(c => c.CommentID == blocked)).Block = true;
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContext();

            var list = await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(ReaderA));

            Assert.That(list!.LatestAuthorCommentId, Is.EqualTo(result));
        }

        [Test]
        public async Task GetEpisodeAnkasAsync_WithoutAuthorComment_LatestAuthorCommentIdIsNull()
        {
            await AddCommentAsync(ReaderA, deadline: null);
            await using var context = _database.CreateContext();

            var list = await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(ReaderA));

            Assert.That(list!.LatestAuthorCommentId, Is.Null);
        }

        [TestCase(null)]
        [TestCase(AuthorId)]
        public async Task GetEpisodeAnkasAsync_ByAnonymousOrAuthor_DoesNotTellWhetherSubmitted(string? userId)
        {
            await AddCommentAsync(AuthorId, Now.AddMinutes(10));
            await using var context = _database.CreateContext();

            var list = await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(userId));

            Assert.That(list!.Ankas.Single().HasCurrentUserAnka, Is.Null);
        }

        [Test]
        public async Task GetEpisodeAnkasAsync_AfterDraw_IsDrawn()
        {
            int commentId = await AddCommentAsync(AuthorId, Now.AddMinutes(-1));
            int anka = await AddAnkaAsync(commentId, ReaderA, "往北走");
            await using var context = _database.CreateContext();
            await CreateService(context).DrawAsync(commentId, AuthorId, [Adopt(anka)]);

            var list = await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(ReaderA));

            Assert.That(list!.Ankas.Single().IsDrawn, Is.True);
        }

        [TestCase(null, false)]
        [TestCase(ReaderA, false)]
        [TestCase(AuthorId, true)]
        public async Task GetEpisodeAnkasAsync_ScheduledEpisode_VisibleOnlyToAuthor(string? userId, bool isVisible)
        {
            await AddCommentAsync(AuthorId, Now.AddMinutes(10));
            await using (var setup = _database.CreateContext())
            {
                // PublishAt 是 UTC：比測試的「現在」晚一小時
                (await setup.Episodes.SingleAsync()).PublishAt = Now.AddHours(-8).AddHours(1);
                await setup.SaveChangesAsync();
            }
            await using var context = _database.CreateContext();

            var list = await CreateService(context).GetEpisodeAnkasAsync(EpisodeId, new ContentViewer(userId));

            Assert.That(list != null, Is.EqualTo(isVisible));
        }

        [Test]
        public async Task GetEpisodeAnkasAsync_UnknownEpisode_ReturnsNull()
        {
            await using var context = _database.CreateContext();

            Assert.That(await CreateService(context).GetEpisodeAnkasAsync(EpisodeId + 1, ContentViewer.Anonymous), Is.Null);
        }

        /// <summary>
        /// 採用一則安價的過濾結果
        /// </summary>
        /// <param name="messageId">安價的回覆 ID</param>
        private static AnkaReviewDto Adopt(int messageId) => new() { MessageId = messageId, Adopted = true };

        /// <summary>
        /// 建立「現在」固定為 <see cref="Now"/> 的服務
        /// </summary>
        /// <param name="context">資料庫</param>
        private static AnkaService CreateService(ApplicationDbContext context)
        {
            var utcNow = new DateTimeOffset(Now.AddHours(-8), TimeSpan.Zero);
            return new AnkaService(context, new FixedTimeProvider(utcNow));
        }

        /// <summary>
        /// 新增一則章節留言
        /// </summary>
        /// <param name="profileId">留言者</param>
        /// <param name="deadline">安價截止時間；null 表示沒有開放安價</param>
        /// <returns>留言 ID</returns>
        private async Task<int> AddCommentAsync(string profileId, DateTime? deadline)
        {
            await using var setup = _database.CreateContext();
            var comment = new Comment { Content = "<p>安價</p>", ProfileID = profileId, EpisodeID = EpisodeId, UpdateTime = Now.AddDays(-1), AnkaDeadline = deadline };
            setup.Comments.Add(comment);
            await setup.SaveChangesAsync();
            return comment.CommentID;
        }

        /// <summary>
        /// 新增一則安價回覆
        /// </summary>
        /// <param name="commentId">開放安價的留言</param>
        /// <param name="profileId">提出的讀者；null 表示帳號已刪除</param>
        /// <param name="content">安價內容</param>
        /// <param name="isBlocked">是否已封鎖</param>
        /// <returns>回覆 ID</returns>
        private async Task<int> AddAnkaAsync(int commentId, string? profileId, string content, bool isBlocked = false)
        {
            await using var setup = _database.CreateContext();
            var message = new Message { CommentID = commentId, ProfileID = profileId, Content = content, IsAnka = true, Block = isBlocked, UpdateTime = Now.AddHours(-2) };
            setup.Messages.Add(message);
            await setup.SaveChangesAsync();
            return message.MessageID;
        }

        /// <summary>
        /// 讀出留言的安價截止時間
        /// </summary>
        /// <param name="commentId">留言 ID</param>
        private async Task<DateTime?> GetDeadlineAsync(int commentId)
        {
            await using var check = _database.CreateContext();
            return (await check.Comments.SingleAsync(c => c.CommentID == commentId)).AnkaDeadline;
        }
    }
}
