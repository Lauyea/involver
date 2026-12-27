using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 作者標記「這一篇依哪次投票寫成」：可選的投票、預設值的推斷與驗證（<see cref="EpisodeVotingLink"/>）
    /// </summary>
    [TestFixture]
    public class EpisodeVotingLinkTests
    {
        private const string AuthorId = "author";
        private const string OtherAuthorId = "author2";

        private static readonly DateTime Now = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            AddUser(context, AuthorId, 1);
            AddUser(context, OtherAuthorId, 2);
            context.Novels.AddRange(
                new Novel { NovelID = 1, Title = "作品一", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) },
                new Novel { NovelID = 2, Title = "作品二", Introduction = "介紹介紹", ProfileID = OtherAuthorId, CreateTime = new DateTime(2026, 1, 1) });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task GetCandidatesAsync_WithMixedVotings_ReturnsOnlyEndedVotingsOfSameNovelBeforeEpisode()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddVoting(context, 2, episodeId: 1, endedAt: null);
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(-8), deleted: true);
                AddVoting(context, 3, episodeId: 2, endedAt: Now.AddDays(-7));
                AddEpisode(context, 3, novelId: 2, publishAt: Now.AddDays(-6));
                AddVoting(context, 4, episodeId: 3, endedAt: Now.AddDays(-5));
                AddEpisode(context, 4, novelId: 1, publishAt: Now.AddDays(-4));
                AddVoting(context, 5, episodeId: 4, endedAt: Now.AddDays(-3));
                AddEpisode(context, 5, novelId: 1, publishAt: Now.AddDays(-2));
                AddVoting(context, 6, episodeId: 5, endedAt: Now.AddDays(-1));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: 5);

            // 未結束（2）、章節已刪除（3）、別的作品（4）、這一集自己的投票（6）都不列出；新的章節在前
            Assert.That(candidates.Select(c => c.VotingId), Is.EqualTo(new[] { 5, 1 }));
        }

        [Test]
        public async Task GetCandidatesAsync_WhenCommentIsBlocked_ExcludesOnlyItsVoting()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddVoting(context, 2, episodeId: 1, endedAt: Now.AddDays(-8));
                context.Comments.Add(new Comment { CommentID = 1, Content = "第一回合", ProfileID = AuthorId, EpisodeID = 1, Voting = context.Votings.Local.Single(v => v.VotingID == 1) });
                context.Comments.Add(new Comment { CommentID = 2, Content = "第二回合", ProfileID = AuthorId, EpisodeID = 1, Block = true, Voting = context.Votings.Local.Single(v => v.VotingID == 2) });
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);

            Assert.That(candidates.Select(c => c.VotingId), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task GetCandidatesAsync_WhenCreatingEpisode_ReturnsEndedVotingsOfAllEpisodes()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(-8));
                AddVoting(context, 2, episodeId: 2, endedAt: Now.AddDays(-7));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);

            Assert.That(candidates.Select(c => c.VotingId), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(candidates[0].EpisodeTitle, Is.EqualTo("第 2 集"));
        }

        [Test]
        public async Task GetCandidatesAsync_WhenVotingLinkedByOtherEpisode_ExcludesIt()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddVoting(context, 2, episodeId: 1, endedAt: Now.AddDays(-9));
                AddVoting(context, 3, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(-8), basedOnVotingId: 1);
                AddEpisode(context, 3, novelId: 1, publishAt: Now.AddDays(-7), basedOnVotingId: 2, deleted: true);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var creating = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);
            var editingSecond = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: 2);

            // 一場投票只對應一個章節：第 2 集用掉的投票 1 不列出；已刪除章節的標記不算；編輯第 2 集時自己的標記仍可選
            Assert.That(creating.Select(c => c.VotingId), Is.EqualTo(new[] { 3, 2 }));
            Assert.That(editingSecond.Select(c => c.VotingId), Is.EqualTo(new[] { 3, 2, 1 }));
        }

        [Test]
        public async Task GetDefaultVotingIdAsync_WhenPreviousEpisodeHasEndedVotings_ReturnsLatestEnded()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(-8));
                AddVoting(context, 2, episodeId: 2, endedAt: Now.AddDays(-5));
                AddVoting(context, 3, episodeId: 2, endedAt: Now.AddDays(-6));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);
            var votingId = await EpisodeVotingLink.GetDefaultVotingIdAsync(query, novelId: 1, candidates, Now);

            Assert.That(votingId, Is.EqualTo(2));
        }

        [Test]
        public async Task GetDefaultVotingIdAsync_WhenPreviousEpisodeHasNoEndedVoting_ReturnsNull()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(-8));
                AddVoting(context, 2, episodeId: 2, endedAt: null);
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);
            var votingId = await EpisodeVotingLink.GetDefaultVotingIdAsync(query, novelId: 1, candidates, Now);

            // 上一集的投票還沒結束，不往更早的章節找
            Assert.That(candidates, Has.Count.EqualTo(1));
            Assert.That(votingId, Is.Null);
        }

        [Test]
        public async Task GetDefaultVotingIdAsync_WhenNoCandidates_ReturnsNull()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);
            var votingId = await EpisodeVotingLink.GetDefaultVotingIdAsync(query, novelId: 1, candidates, Now);

            Assert.That(candidates, Is.Empty);
            Assert.That(votingId, Is.Null);
        }

        [Test]
        public async Task GetDefaultVotingIdAsync_WhenLatestEpisodeIsScheduledLater_UsesEpisodePublishedBeforeIt()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 1, publishAt: Now.AddDays(3));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);
            var votingId = await EpisodeVotingLink.GetDefaultVotingIdAsync(query, novelId: 1, candidates, Now);

            // 排定在未來的第 2 集比現在發布的新章節晚，不算上一集
            Assert.That(votingId, Is.EqualTo(1));
        }

        [Test]
        public async Task IsAllowed_WithVotingFromOtherNovel_ReturnsFalse()
        {
            using (var context = _database.CreateContext())
            {
                AddEpisode(context, 1, novelId: 1, publishAt: Now.AddDays(-10));
                AddVoting(context, 1, episodeId: 1, endedAt: Now.AddDays(-9));
                AddEpisode(context, 2, novelId: 2, publishAt: Now.AddDays(-8));
                AddVoting(context, 2, episodeId: 2, endedAt: Now.AddDays(-7));
                await context.SaveChangesAsync();
            }

            using var query = _database.CreateContext();
            var candidates = await EpisodeVotingLink.GetCandidatesAsync(query, novelId: 1, episodeId: null);

            Assert.That(EpisodeVotingLink.IsAllowed(candidates, 2), Is.False);
            Assert.That(EpisodeVotingLink.IsAllowed(candidates, 1), Is.True);
            Assert.That(EpisodeVotingLink.IsAllowed(candidates, null), Is.True);
        }

        [Test]
        public void IsAllowed_WhenKeepingCurrentMark_ReturnsTrue()
        {
            Assert.That(EpisodeVotingLink.IsAllowed([], 7, currentVotingId: 7), Is.True);
            Assert.That(EpisodeVotingLink.IsAllowed([], 8, currentVotingId: 7), Is.False);
        }

        [Test]
        public void FindPreviousEpisodeId_WithSiblings_ReturnsLatestEarlierPublishedEpisode()
        {
            var siblings = new (int EpisodeId, DateTime? PublishAt)[]
            {
                (1, Now.AddDays(-10)),
                (2, null),
                (3, Now.AddDays(5)),
                (4, Now.AddDays(-1)),
            };

            Assert.That(EpisodeVotingLink.FindPreviousEpisodeId(siblings, 4, Now), Is.EqualTo(2));
            Assert.That(EpisodeVotingLink.FindPreviousEpisodeId(siblings, null, Now), Is.EqualTo(4));
            Assert.That(EpisodeVotingLink.FindPreviousEpisodeId(siblings, 1, Now), Is.Null);
        }

        /// <summary>
        /// 新增會員與個人檔案
        /// </summary>
        private static void AddUser(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }

        /// <summary>
        /// 新增章節；發布時間與更新時間相同
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId, DateTime publishAt, bool deleted = false, int? basedOnVotingId = null)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                Title = $"第 {id} 集",
                Content = "內容",
                NovelID = novelId,
                OwnerID = novelId == 1 ? AuthorId : OtherAuthorId,
                PublishAt = publishAt,
                UpdateTime = publishAt,
                IsDeleted = deleted,
                BasedOnVotingID = basedOnVotingId,
            });
        }

        /// <summary>
        /// 新增投票；有結束時間就視為已結束
        /// </summary>
        private static void AddVoting(ApplicationDbContext context, int id, int episodeId, DateTime? endedAt)
        {
            context.Votings.Add(new Voting
            {
                VotingID = id,
                Title = $"投票 {id}",
                EpisodeID = episodeId,
                Policy = PolicyType.Equality,
                Limit = LimitType.Time,
                End = endedAt != null,
                EndedAt = endedAt,
            });
        }
    }
}
