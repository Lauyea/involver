using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 一次找出多則評論所在的頁面（互動紀錄的留言與讚的連結）
    /// </summary>
    [TestFixture]
    public class CommentTargetsTests
    {
        private const string AuthorId = "author";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId, Email = "author@example.com" });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "小說", Introduction = "介紹介紹", ProfileID = AuthorId });
            context.Episodes.Add(new Episode { EpisodeID = 2, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = AuthorId });
            context.Articles.AddRange(
                new Article { ArticleID = 3, Title = "文章", Content = "內容", ProfileID = AuthorId, Type = ArticleType.General },
                new Article { ArticleID = 4, Title = "公告", Content = "內容", ProfileID = AuthorId, Type = ArticleType.Announcement },
                new Article { ArticleID = 5, Title = "建議", Content = "內容", ProfileID = AuthorId, Type = ArticleType.Feedback });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task ResolveManyAsync_EachSection_ReturnsMatchingUrls()
        {
            var comments = new[]
            {
                NewComment(10, novelId: 1),
                NewComment(11, episodeId: 2),
                NewComment(12, articleId: 3),
                NewComment(13, articleId: 4),
                NewComment(14, articleId: 5),
            };

            await using var context = _database.CreateContext();
            var targets = await CommentTargets.ResolveManyAsync(context, comments);

            Assert.Multiple(() =>
            {
                Assert.That(targets[10].RepliesUrl(10), Is.EqualTo("/Novels/Details/1#comment-10-messages"));
                Assert.That(targets[10].RepliesUrl(10, 7), Is.EqualTo("/Novels/Details/1#comment-10-message-7"));
                Assert.That(targets[11].CommentUrl(11), Is.EqualTo("/Episodes/Details?id=2#comment-11"));
                Assert.That(targets[12].DetailsUrl, Is.EqualTo("/Articles/Details?id=3"));
                Assert.That(targets[13].DetailsUrl, Is.EqualTo("/Announcements/Details?id=4"));
                Assert.That(targets[14].DetailsUrl, Is.EqualTo("/Feedbacks/Details?id=5"));
                Assert.That(targets[13].Title, Is.EqualTo("公告"));
            });
        }

        [Test]
        public async Task ResolveManyAsync_MissingWorkOrNullComment_SkipsThem()
        {
            var comments = new[]
            {
                NewComment(20, novelId: 999),
                null!,
                NewComment(21, novelId: 1),
                NewComment(21, novelId: 1),
            };

            await using var context = _database.CreateContext();
            var targets = await CommentTargets.ResolveManyAsync(context, comments);

            Assert.That(targets.Keys, Is.EquivalentTo(new[] { 21 }));
        }

        [Test]
        public async Task ResolveManyAsync_Empty_ReturnsEmpty()
        {
            await using var context = _database.CreateContext();
            var targets = await CommentTargets.ResolveManyAsync(context, Enumerable.Empty<Comment>());

            Assert.That(targets, Is.Empty);
        }

        /// <summary>
        /// 建立只有所在作品 ID 的評論（不寫入資料庫）
        /// </summary>
        private static Comment NewComment(int id, int? novelId = null, int? episodeId = null, int? articleId = null) => new()
        {
            CommentID = id,
            Content = "評論",
            NovelID = novelId,
            EpisodeID = episodeId,
            ArticleID = articleId,
            ProfileID = AuthorId,
        };
    }
}
