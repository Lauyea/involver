using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #296：進行中投票的共用條件與「最接近截止」排序（首頁與作品頁共用）
    /// </summary>
    [TestFixture]
    public class OpenVotingsTests
    {
        private SqliteTestDatabase _database = null!;
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            _now = DateTime.Now;
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
            context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", EnrollmentDate = _now, LastTimeLogin = _now });
            context.Novels.Add(new Novel
            {
                NovelID = 1,
                Title = "作品",
                Introduction = "介紹介紹介紹",
                ProfileID = "author",
                CreateTime = _now,
                UpdateTime = _now,
            });
            context.Episodes.Add(new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1, OwnerID = "author", UpdateTime = _now });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task WhereOpen_WithVariousStates_KeepsOnlyVotableOnes()
        {
            await AddVotingsAsync(
                Voting(1, LimitType.Time, deadLine: _now.AddDays(1)),
                Voting(2, LimitType.Time, deadLine: _now.AddMinutes(-1)),
                Voting(3, LimitType.Time, deadLine: _now.AddDays(1), end: true),
                Voting(4, LimitType.Number, numberLimit: 10, totalNumber: 9),
                Voting(5, LimitType.Number, numberLimit: 10, totalNumber: 10),
                Voting(6, LimitType.Value, coinLimit: 100, totalCoins: 99),
                Voting(7, LimitType.Value, coinLimit: 100, totalCoins: 100),
                Voting(8, LimitType.Time, deadLine: null));

            await using var context = _database.CreateContext();
            var ids = await context.Votings.WhereOpen(_now).Select(v => v.VotingID).ToListAsync();

            Assert.That(ids, Is.EquivalentTo(new[] { 1, 4, 6 }), "已結束、過期、達到人數或 In 幣上限、限時卻沒有期限的投票都不算進行中");
        }

        [Test]
        public async Task WhereOpen_WhenCommentIsBlocked_ExcludesOnlyItsVoting()
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Comments.Add(new Comment { CommentID = 1, Content = "第一回合", ProfileID = "author", EpisodeID = 1, UpdateTime = _now });
                setup.Comments.Add(new Comment { CommentID = 2, Content = "第二回合", ProfileID = "author", EpisodeID = 1, UpdateTime = _now, Block = true });
                await setup.SaveChangesAsync();
            }

            var onVisibleComment = Voting(2, LimitType.Time, deadLine: _now.AddDays(1));
            onVisibleComment.CommentID = 1;
            var onBlockedComment = Voting(3, LimitType.Time, deadLine: _now.AddDays(1));
            onBlockedComment.CommentID = 2;
            await AddVotingsAsync(Voting(1, LimitType.Time, deadLine: _now.AddDays(1)), onVisibleComment, onBlockedComment);

            await using var context = _database.CreateContext();
            var ids = await context.Votings.WhereOpen(_now).Select(v => v.VotingID).ToListAsync();

            Assert.That(ids, Is.EquivalentTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task OrderByClosingSoon_WithAndWithoutDeadLine_PutsNearestDeadLineFirst()
        {
            await AddVotingsAsync(
                Voting(1, LimitType.Number, numberLimit: 10, createTime: _now.AddHours(-2)),
                Voting(2, LimitType.Time, deadLine: _now.AddDays(3)),
                Voting(3, LimitType.Time, deadLine: _now.AddHours(5)),
                Voting(4, LimitType.Number, numberLimit: 10, createTime: _now.AddHours(-1)));

            await using var context = _database.CreateContext();
            var ids = await context.Votings.OrderByClosingSoon().Select(v => v.VotingID).ToListAsync();

            Assert.That(ids, Is.EqualTo(new[] { 3, 2, 4, 1 }), "有期限的依期限先後，沒有期限的排在後面、新的在前");
        }

        /// <summary>
        /// 把投票加到第一章
        /// </summary>
        private async Task AddVotingsAsync(params Voting[] votings)
        {
            await using var context = _database.CreateContext();
            context.Votings.AddRange(votings);
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 建立第一章的投票，只設定要測的欄位
        /// </summary>
        private Voting Voting(
            int id,
            LimitType limit,
            DateTime? deadLine = null,
            int? numberLimit = null,
            int totalNumber = 0,
            int? coinLimit = null,
            int totalCoins = 0,
            bool end = false,
            DateTime? createTime = null) => new()
            {
                VotingID = id,
                Title = $"投票{id}",
                EpisodeID = 1,
                OwnerID = "author",
                Limit = limit,
                DeadLine = deadLine,
                NumberLimit = numberLimit,
                TotalNumber = totalNumber,
                CoinLimit = coinLimit,
                TotalCoins = totalCoins,
                End = end,
                CreateTime = createTime ?? _now,
            };
    }
}
