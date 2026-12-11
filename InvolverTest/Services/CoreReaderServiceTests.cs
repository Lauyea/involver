using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services;
using Involver.Services.NotificationSetterService;
using Involver.Services.Profiles;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 核心讀者（Issue #340）：候選門檻與指標、勾選與撤銷的權限、通知、「我的參與」的身分
    /// </summary>
    [TestFixture]
    public class CoreReaderServiceTests
    {
        private const string AuthorId = "author";

        /// <summary>
        /// 評論 5 則（達到評論門檻）
        /// </summary>
        private const string CommenterId = "commenter";

        /// <summary>
        /// 投票 3 次、Involve 150 In 幣（達到兩個門檻）
        /// </summary>
        private const string VoterId = "voter";

        /// <summary>
        /// 只評論 1 則（沒有達到任何門檻）
        /// </summary>
        private const string CasualId = "casual";

        /// <summary>
        /// 系列裡的小說
        /// </summary>
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;
        private INotificationSetter _notifications = null!;
        private int _seriesId;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _notifications = Substitute.For<INotificationSetter>();
            using var context = _database.CreateContext();
            AddProfile(context, AuthorId, 1);
            AddProfile(context, CommenterId, 2);
            AddProfile(context, VoterId, 3);
            AddProfile(context, CasualId, 4);
            var series = new Series { ProfileId = AuthorId, Title = "中土世界", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.Add(series);
            await context.SaveChangesAsync();
            _seriesId = series.SeriesId;

            context.Novels.Add(new Novel
            {
                NovelID = NovelId,
                Title = "小說",
                Introduction = "介紹介紹介紹",
                ProfileID = AuthorId,
                SeriesId = _seriesId,
                CreateTime = DateTime.Now,
                UpdateTime = DateTime.Now,
            });
            context.Episodes.Add(new Episode { EpisodeID = 11, NovelID = NovelId, Title = "第一章", Content = "內容", OwnerID = AuthorId, UpdateTime = DateTime.Now });
            await context.SaveChangesAsync();

            for (var i = 0; i < 5; i++)
            {
                AddComment(context, CommenterId);
            }

            AddComment(context, CasualId);

            // 作者自己的評論不算
            for (var i = 0; i < 6; i++)
            {
                AddComment(context, AuthorId);
            }

            for (var votingId = 1; votingId <= 3; votingId++)
            {
                var option = new NormalOption { NormalOptionID = votingId, VotingID = votingId, Content = "選項" };
                context.Votings.Add(new Voting { VotingID = votingId, Title = $"投票{votingId}", EpisodeID = 11, CreateTime = DateTime.Now, NormalOptions = [option] });
                context.Votes.Add(new Vote { OwnerID = VoterId, NormalOptionID = votingId, Value = 1 });
            }

            context.Involvings.Add(new Involving { InvolverID = VoterId, NovelID = NovelId, Value = 150, TotalValue = 150, LastTime = DateTime.Now });
            context.Follows.Add(new Follow { FollowerID = CasualId, NovelID = NovelId, UpdateTime = DateTime.Now.AddDays(-3) });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetPageAsync_WithReaders_ListsOnlyThresholdCandidatesWithMetrics()
        {
            using var context = _database.CreateContext();

            var page = await CreateService(context).GetPageAsync(AuthorId, _seriesId, CoreReaderSort.Involving);

            Assert.That(page, Is.Not.Null);
            Assert.That(page!.Candidates.Select(c => c.ProfileId), Is.EqualTo(new[] { VoterId, CommenterId }));
            var voter = page.Candidates[0];
            Assert.That(voter.Votes, Is.EqualTo(3));
            Assert.That(voter.Involving, Is.EqualTo(150m));
            Assert.That(page.Candidates[1].Comments, Is.EqualTo(5));
        }

        [Test]
        public async Task GetPageAsync_WhenNotOwner_ReturnsNull()
        {
            using var context = _database.CreateContext();

            var page = await CreateService(context).GetPageAsync(VoterId, _seriesId, CoreReaderSort.Votes);

            Assert.That(page, Is.Null);
        }

        [Test]
        public async Task AddAsync_WithCandidates_AddsAndNotifiesOnlyCandidates()
        {
            using (var context = _database.CreateContext())
            {
                var added = await CreateService(context).AddAsync(AuthorId, _seriesId, [CommenterId, CasualId, AuthorId]);
                Assert.That(added, Is.EqualTo(1));
            }

            using var check = _database.CreateContext();
            var service = CreateService(check);
            Assert.That(await service.IsCoreReaderAsync(_seriesId, CommenterId), Is.True);
            Assert.That(await service.IsCoreReaderAsync(_seriesId, CasualId), Is.False);
            await _notifications.Received(1).ForCoreReaderAddedAsync(CommenterId, AuthorId, _seriesId, "中土世界", Arg.Any<CancellationToken>());

            var page = await service.GetPageAsync(AuthorId, _seriesId, CoreReaderSort.Votes);
            Assert.That(page!.Members.Select(m => m.ProfileId), Is.EqualTo(new[] { CommenterId }));
            Assert.That(page.Candidates.Select(c => c.ProfileId), Does.Not.Contain(CommenterId));
        }

        [Test]
        public async Task AddAsync_WhenNotOwner_ReturnsNullAndAddsNothing()
        {
            using var context = _database.CreateContext();

            var added = await CreateService(context).AddAsync(VoterId, _seriesId, [CommenterId]);

            Assert.That(added, Is.Null);
            Assert.That(await context.CoreReaders.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task RemoveAsync_WithMember_RemovesAndNotifiesGently()
        {
            using (var context = _database.CreateContext())
            {
                await CreateService(context).AddAsync(AuthorId, _seriesId, [VoterId]);
            }

            using (var context = _database.CreateContext())
            {
                var removed = await CreateService(context).RemoveAsync(AuthorId, _seriesId, VoterId);
                Assert.That(removed, Is.True);
            }

            using var check = _database.CreateContext();
            Assert.That(await CreateService(check).IsCoreReaderAsync(_seriesId, VoterId), Is.False);
            await _notifications.Received(1).ForCoreReaderRemovedAsync(VoterId, _seriesId, "中土世界", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RemoveAsync_WhenNotOwner_KeepsMember()
        {
            using (var context = _database.CreateContext())
            {
                await CreateService(context).AddAsync(AuthorId, _seriesId, [VoterId]);
            }

            using var check = _database.CreateContext();
            var removed = await CreateService(check).RemoveAsync(CommenterId, _seriesId, VoterId);

            Assert.That(removed, Is.False);
            Assert.That(await CreateService(check).IsCoreReaderAsync(_seriesId, VoterId), Is.True);
        }

        [Test]
        public async Task IsCoreReaderAsync_WhenSeriesDeleted_ReturnsFalse()
        {
            using (var context = _database.CreateContext())
            {
                await CreateService(context).AddAsync(AuthorId, _seriesId, [VoterId]);
                await context.Series.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDeleted, true));
            }

            using var check = _database.CreateContext();
            var service = CreateService(check);
            Assert.That(await service.IsCoreReaderAsync(_seriesId, VoterId), Is.False);
            Assert.That(await service.FilterCoreReadersAsync(_seriesId, [VoterId]), Is.Empty);
            Assert.That(await service.GetSeriesOfReaderAsync(VoterId), Is.Empty);
        }

        [Test]
        public async Task GetIdentitiesAsync_WhenCoreReader_ReturnsSeriesIdentity()
        {
            using (var context = _database.CreateContext())
            {
                await CreateService(context).AddAsync(AuthorId, _seriesId, [VoterId]);
            }

            using var check = _database.CreateContext();
            var identities = await new ProfileParticipationService(check, CreateService(check)).GetIdentitiesAsync(VoterId);

            Assert.That(identities, Has.Count.EqualTo(1));
            Assert.That(identities[0].Text, Is.EqualTo("你是《中土世界》的核心讀者"));
            Assert.That(identities[0].Url, Is.EqualTo($"/Series/{_seriesId}"));
        }

        [Test]
        public async Task GetSeriesIdOfCommentAsync_WithNovelAndEpisodeComments_ReturnsSeriesOfNovel()
        {
            using var context = _database.CreateContext();
            var episodeComment = new Comment { Content = "章節評論", ProfileID = CasualId, EpisodeID = 11, UpdateTime = DateTime.Now };
            var looseNovel = new Novel { NovelID = 2, Title = "單本", Introduction = "介紹介紹介紹", ProfileID = AuthorId, CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            var looseComment = new Comment { Content = "評論", ProfileID = CasualId, NovelID = 2, UpdateTime = DateTime.Now };
            context.Novels.Add(looseNovel);
            context.Comments.AddRange(episodeComment, looseComment);
            await context.SaveChangesAsync();
            var novelCommentId = await context.Comments.Where(c => c.NovelID == NovelId).Select(c => c.CommentID).FirstAsync();
            var service = CreateService(context);

            Assert.That(await service.GetSeriesIdOfCommentAsync(novelCommentId), Is.EqualTo(_seriesId));
            Assert.That(await service.GetSeriesIdOfCommentAsync(episodeComment.CommentID), Is.EqualTo(_seriesId));
            Assert.That(await service.GetSeriesIdOfCommentAsync(looseComment.CommentID), Is.Null);
            Assert.That(await service.GetSeriesIdOfCommentAsync(-1), Is.Null);
        }

        [Test]
        public async Task GetLabelAsync_WhenSeriesDeleted_ReturnsNull()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.GetLabelAsync(_seriesId), Is.EqualTo("《中土世界》的核心讀者"));

            var series = await context.Series.SingleAsync(s => s.SeriesId == _seriesId);
            series.IsDeleted = true;
            await context.SaveChangesAsync();

            Assert.That(await service.GetLabelAsync(_seriesId), Is.Null);
        }

        [Test]
        public void Sort_ByFollowDays_OrdersDescendingThenByName()
        {
            var sorted = CoreReaderService.Sort(
                [
                    new CoreReaderMetrics("a", "乙", 0, 0, 40, 0),
                    new CoreReaderMetrics("b", "甲", 0, 0, 40, 0),
                    new CoreReaderMetrics("c", "丙", 0, 0, 90, 0),
                ],
                CoreReaderSort.FollowDays);

            Assert.That(sorted.Select(m => m.ProfileId), Is.EqualTo(new[] { "c", "a", "b" }));
        }

        /// <summary>
        /// 建立服務，通知用替身記錄
        /// </summary>
        private CoreReaderService CreateService(ApplicationDbContext context) => new(context, _notifications);

        /// <summary>
        /// 建立使用者與 Profile
        /// </summary>
        private static void AddProfile(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }

        /// <summary>
        /// 在系列的小說留一則評論
        /// </summary>
        private static void AddComment(ApplicationDbContext context, string profileId)
        {
            context.Comments.Add(new Comment { Content = "評論", ProfileID = profileId, NovelID = NovelId, UpdateTime = DateTime.Now });
        }
    }
}
