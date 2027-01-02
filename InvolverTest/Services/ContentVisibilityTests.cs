using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// ContentVisibility 的規則表：每一種狀態下，誰看得到、誰能互動。
    /// 章節的狀態包含所屬的小說；評論、回覆、贊同與投票跟著所在的作品
    /// </summary>
    [TestFixture]
    public class ContentVisibilityTests
    {
        private const string AuthorId = "author";
        private const string MemberId = "member";
        private const string InsiderId = "insider";

        private const string Open = "公開";
        private const string Blocked = "封鎖";
        private const string Deleted = "刪除";
        private const string Scheduled = "排定";
        private const string EpisodeDeleted = "章節刪除";
        private const string BlockedAndDeleted = "封鎖又刪除";
        private const string BlockedAndScheduled = "封鎖又排定";
        private const string Private = "私人";
        private const string PrivateAndBlocked = "私人又封鎖";
        private const string MembersComment = "成員發言";

        private static readonly DateTime NowUtc = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        private static readonly Dictionary<string, ContentViewer> Viewers = new()
        {
            ["訪客"] = ContentViewer.Anonymous,
            ["會員"] = new ContentViewer(MemberId),
            ["成員"] = new ContentViewer(InsiderId),
            ["作者"] = new ContentViewer(AuthorId),
            ["管理者"] = new ContentViewer("manager", CanModerateNovels: true, CanModerateArticles: true),
            ["管理員"] = new ContentViewer("admin", CanModerateNovels: true, CanEditNovels: true, CanModerateArticles: true),
        };

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 1;
            foreach (var id in new[] { AuthorId, MemberId, InsiderId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }

            context.SaveChanges();

            AddNovel(context, Open);
            AddNovel(context, Blocked, block: true);
            AddNovel(context, Deleted, isDeleted: true);
            AddNovel(context, BlockedAndDeleted, block: true, isDeleted: true);
            AddNovel(context, Scheduled, publishAt: NowUtc.AddDays(1));
            AddNovel(context, BlockedAndScheduled, block: true, publishAt: NowUtc.AddDays(1));
            AddNovel(context, EpisodeDeleted, isEpisodeDeleted: true);
            AddNovel(context, Private, visibility: NovelVisibility.MembersOnly);
            AddNovel(context, PrivateAndBlocked, block: true, visibility: NovelVisibility.MembersOnly);
            AddNovel(context, MembersComment, commentPolicy: NovelCommentPolicy.MembersOnly);

            AddArticle(context, Open);
            AddArticle(context, Blocked, block: true);
            AddArticle(context, Deleted, isDeleted: true);
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase("訪客", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("會員", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("成員", Open, MembersComment, Scheduled, EpisodeDeleted, Private)]
        [TestCase("作者", Open, MembersComment, Scheduled, EpisodeDeleted, Blocked, BlockedAndScheduled, Private, PrivateAndBlocked)]
        [TestCase("管理者", Open, MembersComment, Scheduled, EpisodeDeleted, Blocked, BlockedAndScheduled, Deleted, BlockedAndDeleted)]
        public async Task WhereListed_Novels_ListsPrivateOnlyToAuthorAndMembers(string viewer, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var novels = await context.Novels.WhereListed(Viewers[viewer]).Select(n => n.Title).ToListAsync();

            Assert.That(novels, Is.EquivalentTo(expected));
        }

        [TestCase("訪客", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("會員", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("成員", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("作者", Open, MembersComment, Scheduled, EpisodeDeleted, Private, PrivateAndBlocked)]
        [TestCase("管理者", Open, MembersComment, Scheduled, EpisodeDeleted, Private, PrivateAndBlocked)]
        public async Task WhereListedInCreations_Novels_ListsPrivateOnlyToAuthorAndManagers(string viewer, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var novels = await context.Novels.WhereListedInCreations(AuthorId, Viewers[viewer]).Select(n => n.Title).ToListAsync();

            Assert.That(novels, Is.EquivalentTo(expected));
        }

        [TestCase("訪客", Open)]
        [TestCase("會員", Open)]
        [TestCase("作者", Open, Blocked)]
        [TestCase("管理者", Open, Blocked, Deleted)]
        [TestCase("管理員", Open, Blocked, Deleted)]
        public async Task WhereReadable_Articles_FollowsRules(string viewer, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var articles = await context.Articles.WhereReadable(Viewers[viewer]).Select(a => a.Title).ToListAsync();
            var comments = await context.Comments
                .WhereReadable(Viewers[viewer], NowUtc)
                .Where(c => c.ArticleID != null)
                .Select(c => c.Article!.Title)
                .ToListAsync();

            Assert.That(articles, Is.EquivalentTo(expected));
            Assert.That(comments, Is.EquivalentTo(expected));
        }

        [TestCase("訪客", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("會員", Open, MembersComment, Scheduled, EpisodeDeleted)]
        [TestCase("成員", Open, MembersComment, Scheduled, EpisodeDeleted, Private)]
        [TestCase("作者", Open, MembersComment, Scheduled, EpisodeDeleted, Blocked, BlockedAndScheduled, Private, PrivateAndBlocked)]
        [TestCase("管理者", Open, MembersComment, Scheduled, EpisodeDeleted, Blocked, BlockedAndScheduled, Deleted, BlockedAndDeleted, Private, PrivateAndBlocked)]
        [TestCase("管理員", Open, MembersComment, Scheduled, EpisodeDeleted, Blocked, BlockedAndScheduled, Deleted, BlockedAndDeleted, Private, PrivateAndBlocked)]
        public async Task WhereReadable_Novels_FollowsRules(string viewer, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var novels = await context.Novels.WhereReadable(Viewers[viewer]).Select(n => n.Title).ToListAsync();
            var follows = await context.Follows
                .Where(f => f.NovelID != null)
                .WhereNovelReadable(f => f.Novel!, Viewers[viewer])
                .Select(f => f.Novel!.Title)
                .ToListAsync();
            var comments = await context.Comments
                .WhereReadable(Viewers[viewer], NowUtc)
                .Where(c => c.NovelID != null)
                .Select(c => c.Novel!.Title)
                .ToListAsync();

            Assert.That(novels, Is.EquivalentTo(expected));
            Assert.That(follows, Is.EquivalentTo(expected));
            Assert.That(comments, Is.EquivalentTo(expected));
        }

        [TestCase("訪客", Open, MembersComment)]
        [TestCase("會員", Open, MembersComment)]
        [TestCase("成員", Open, MembersComment, Private)]
        [TestCase("作者", Open, MembersComment, Scheduled, Blocked, BlockedAndScheduled, Private, PrivateAndBlocked)]
        [TestCase("管理者", Open, MembersComment, Blocked, Deleted, BlockedAndDeleted, EpisodeDeleted, Private, PrivateAndBlocked)]
        [TestCase("管理員", Open, MembersComment, Blocked, Deleted, BlockedAndDeleted, EpisodeDeleted, Scheduled, BlockedAndScheduled, Private, PrivateAndBlocked)]
        public async Task WhereReadable_EpisodesAndEverythingUnderThem_FollowsRules(string viewer, params string[] expected)
        {
            await using var context = _database.CreateContext();
            var who = Viewers[viewer];

            var episodes = await context.Episodes.WhereReadable(who, NowUtc).Select(e => e.Novel!.Title).ToListAsync();
            var votings = await context.Votings.WhereReadable(who, NowUtc).Select(v => v.Episode!.Novel!.Title).ToListAsync();
            var byEpisode = await context.Votings.WhereEpisodeReadable(v => v.Episode!, who, NowUtc).Select(v => v.Episode!.Novel!.Title).ToListAsync();
            var comments = await context.Comments
                .WhereReadable(who, NowUtc)
                .Where(c => c.EpisodeID != null)
                .Select(c => c.Episode!.Novel!.Title)
                .ToListAsync();
            var messages = await context.Messages.WhereReadable(who, NowUtc).Select(m => m.Comment!.Episode!.Novel!.Title).ToListAsync();
            var commentAgrees = await context.Agrees
                .WhereReadable(who, NowUtc)
                .Where(a => a.CommentID != null)
                .Select(a => a.Comment!.Episode!.Novel!.Title)
                .ToListAsync();
            var messageAgrees = await context.Agrees
                .WhereReadable(who, NowUtc)
                .Where(a => a.MessageID != null)
                .Select(a => a.Message!.Comment!.Episode!.Novel!.Title)
                .ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(episodes, Is.EquivalentTo(expected), "章節");
                Assert.That(votings, Is.EquivalentTo(expected), "投票");
                Assert.That(byEpisode, Is.EquivalentTo(expected), "指向章節的資料");
                Assert.That(comments, Is.EquivalentTo(expected), "評論");
                Assert.That(messages, Is.EquivalentTo(expected), "回覆");
                Assert.That(commentAgrees, Is.EquivalentTo(expected), "評論的贊同");
                Assert.That(messageAgrees, Is.EquivalentTo(expected), "回覆的贊同");
            });
        }

        [TestCase(null, Open)]
        [TestCase(MemberId, Open)]
        [TestCase(InsiderId, Open, Private, MembersComment)]
        [TestCase(AuthorId, Open, Scheduled, Private, MembersComment)]
        public async Task WhereCommentable_NovelsEpisodesAndComments_RequiresMembershipWhenRestricted(string? profileId, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var episodes = await context.Episodes.WhereCommentable(profileId, NowUtc).Select(e => e.Novel!.Title).ToListAsync();
            var comments = await context.Comments
                .WhereCommentable(profileId, NowUtc)
                .Where(c => c.EpisodeID != null)
                .Select(c => c.Episode!.Novel!.Title)
                .ToListAsync();
            var novels = await context.Novels.WhereCommentable(profileId).Select(n => n.Title).ToListAsync();

            Assert.That(episodes, Is.EquivalentTo(expected));
            Assert.That(comments, Is.EquivalentTo(expected));
            // 小說本身不看章節的狀態
            Assert.That(novels, Is.EquivalentTo(expected.Union([Scheduled, EpisodeDeleted])));
        }

        [TestCase(Open, null, true, true)]
        [TestCase(Blocked, AuthorId, false, false)]
        [TestCase(Private, MemberId, false, false)]
        [TestCase(Private, InsiderId, true, true)]
        [TestCase(Private, AuthorId, true, true)]
        [TestCase(MembersComment, null, true, false)]
        [TestCase(MembersComment, MemberId, true, false)]
        [TestCase(MembersComment, InsiderId, true, true)]
        public async Task GetAccessAsync_ByStateAndViewer_MatchesRules(string title, string? profileId, bool canInteract, bool canComment)
        {
            await using var context = _database.CreateContext();
            var novel = await context.Novels.SingleAsync(n => n.Title == title);

            var access = await context.Novels.GetAccessAsync(novel, profileId);

            Assert.That(access, Is.EqualTo(new NovelAccess(canInteract, canComment)));
        }

        [TestCase(null, Open, MembersComment)]
        [TestCase(MemberId, Open, MembersComment)]
        [TestCase(InsiderId, Open, MembersComment, Private)]
        [TestCase(AuthorId, Open, MembersComment, Private, Scheduled)]
        public async Task WhereInteractable_EpisodesAndComments_OnlyOpenOrOwnScheduled(string? profileId, params string[] expected)
        {
            await using var context = _database.CreateContext();

            var episodes = await context.Episodes.WhereInteractable(profileId, NowUtc).Select(e => e.Novel!.Title).ToListAsync();
            var comments = await context.Comments
                .WhereInteractable(profileId, NowUtc)
                .Where(c => c.EpisodeID != null)
                .Select(c => c.Episode!.Novel!.Title)
                .ToListAsync();

            Assert.That(episodes, Is.EquivalentTo(expected));
            Assert.That(comments, Is.EquivalentTo(expected));
        }

        [Test]
        public async Task WhereHasPublishedEpisode_IgnoresScheduledAndDeletedEpisodes()
        {
            await using var context = _database.CreateContext();

            var novels = await context.Novels.WhereHasPublishedEpisode(NowUtc).Select(n => n.Title).ToListAsync();
            var listed = await context.Novels.WhereReadable(ContentViewer.Anonymous).WhereHasPublishedEpisode(NowUtc).Select(n => n.Title).ToListAsync();

            Assert.That(novels, Is.EquivalentTo(new[] { Open, Blocked, Deleted, BlockedAndDeleted, Private, PrivateAndBlocked, MembersComment }));
            Assert.That(listed, Is.EquivalentTo(new[] { Open, MembersComment }));
        }

        [Test]
        public async Task WhereInteractable_NovelsAndArticles_ExcludesBlockedAndDeleted()
        {
            await using var context = _database.CreateContext();

            var novels = await context.Novels.WhereInteractable(MemberId).Select(n => n.Title).ToListAsync();
            var articles = await context.Articles.WhereInteractable().Select(a => a.Title).ToListAsync();

            Assert.That(novels, Is.EquivalentTo(new[] { Open, Scheduled, EpisodeDeleted, MembersComment }));
            Assert.That(articles, Is.EquivalentTo(new[] { Open }));
        }

        [Test]
        public async Task WhereInteractable_WhenCommentIsBlocked_ExcludesItButStaysReadable()
        {
            await using (var setup = _database.CreateContext())
            {
                await setup.Comments.ExecuteUpdateAsync(s => s.SetProperty(c => c.Block, true));
            }

            await using var context = _database.CreateContext();

            Assert.That(await context.Comments.WhereInteractable(AuthorId, NowUtc).AnyAsync(), Is.False);
            Assert.That(await context.Comments.WhereReadable(ContentViewer.Anonymous, NowUtc).AnyAsync(), Is.True);
        }

        [TestCase("訪客", 3)]
        [TestCase("作者", 5)]
        [TestCase("管理員", 7)]
        public async Task WhereReadable_Involvings_AlwaysIncludesCreators(string viewer, int expected)
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Involvings.Add(NewInvolving(i => i.ProfileID = AuthorId));
                foreach (var articleId in await setup.Articles.Select(a => a.ArticleID).ToListAsync())
                {
                    setup.Involvings.Add(NewInvolving(i => i.ArticleID = articleId));
                }

                foreach (var novelId in await setup.Novels
                    .Where(n => n.Title == Open || n.Title == Blocked || n.Title == Deleted)
                    .Select(n => n.NovelID)
                    .ToListAsync())
                {
                    setup.Involvings.Add(NewInvolving(i => i.NovelID = novelId));
                }

                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var involvings = await context.Involvings.WhereReadable(Viewers[viewer]).ToListAsync();

            Assert.That(involvings, Has.Count.EqualTo(expected));
            Assert.That(involvings.Count(i => i.ProfileID != null), Is.EqualTo(1));
        }

        /// <summary>
        /// 建立一筆會員的 Involve 紀錄
        /// </summary>
        /// <param name="setTarget">設定對象</param>
        /// <returns>紀錄</returns>
        private static Involving NewInvolving(Action<Involving> setTarget)
        {
            var involving = new Involving { InvolverID = MemberId, Value = 1, LastTime = NowUtc };
            setTarget(involving);
            return involving;
        }

        /// <summary>
        /// 建立一部小說：追蹤、小說評論，以及一章裡的投票、評論、回覆與贊同。標題就是狀態
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="title">狀態</param>
        /// <param name="block">小說是否封鎖</param>
        /// <param name="isDeleted">小說是否刪除</param>
        /// <param name="isEpisodeDeleted">章節是否刪除</param>
        /// <param name="publishAt">章節的發布時間</param>
        /// <param name="visibility">誰能看；有限制成員時 InsiderId 是成員</param>
        /// <param name="commentPolicy">誰能發言</param>
        private static void AddNovel(ApplicationDbContext context, string title, bool block = false, bool isDeleted = false, bool isEpisodeDeleted = false, DateTime? publishAt = null, NovelVisibility visibility = NovelVisibility.Public, NovelCommentPolicy commentPolicy = NovelCommentPolicy.Everyone)
        {
            var novel = new Novel { Title = title, Introduction = "介紹", ProfileID = AuthorId, Block = block, IsDeleted = isDeleted, Visibility = visibility, CommentPolicy = commentPolicy };
            if (visibility == NovelVisibility.MembersOnly || commentPolicy == NovelCommentPolicy.MembersOnly)
            {
                context.NovelMembers.Add(new NovelMember { Novel = novel, ProfileId = InsiderId, JoinedAt = NowUtc });
            }

            var episode = new Episode { Title = title, Content = "內容", OwnerID = AuthorId, Novel = novel, IsDeleted = isEpisodeDeleted, PublishAt = publishAt };
            var comment = NewComment(c => c.Episode = episode);
            var message = new Message { Content = "回覆", ProfileID = MemberId, Comment = comment };
            context.Follows.Add(new Follow { FollowerID = MemberId, Novel = novel });
            context.Votings.Add(new Voting { Title = title, OwnerID = AuthorId, Episode = episode });
            context.Comments.Add(NewComment(c => c.Novel = novel));
            context.Messages.Add(message);
            context.Agrees.Add(new Agree { ProfileID = MemberId, Comment = comment });
            context.Agrees.Add(new Agree { ProfileID = MemberId, Message = message });
        }

        /// <summary>
        /// 建立一篇文章與它的評論。標題就是狀態
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="title">狀態</param>
        /// <param name="block">是否封鎖</param>
        /// <param name="isDeleted">是否刪除</param>
        private static void AddArticle(ApplicationDbContext context, string title, bool block = false, bool isDeleted = false)
        {
            var article = new Article { Title = title, Content = "內容", ProfileID = AuthorId, Type = ArticleType.General, Block = block, IsDeleted = isDeleted };
            context.Comments.Add(NewComment(c => c.Article = article));
        }

        /// <summary>
        /// 建立一則會員的評論
        /// </summary>
        /// <param name="setTarget">設定所在的作品</param>
        /// <returns>評論</returns>
        private static Comment NewComment(Action<Comment> setTarget)
        {
            var comment = new Comment { Content = "評論", ProfileID = MemberId, UpdateTime = NowUtc };
            setTarget(comment);
            return comment;
        }
    }
}
