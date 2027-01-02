using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #238：章節閱讀紀錄（讀完率的來源）
    /// </summary>
    [TestFixture]
    public class EpisodeReadServiceTests
    {
        private const string ReaderId = "reader";
        private const string MemberId = "member";
        private const string OutsiderId = "outsider";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            var seqNo = 1;
            foreach (var id in new[] { ReaderId, MemberId, OutsiderId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }

            context.Novels.Add(new Novel { NovelID = 1, Title = "小說", Introduction = "介紹介紹", ProfileID = ReaderId });
            context.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = MemberId });
            context.Episodes.AddRange(
                new Episode { EpisodeID = 1, Title = "第一章", Content = "內容", NovelID = 1 },
                new Episode { EpisodeID = 2, Title = "第二章", Content = "內容", NovelID = 1 });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task MarkReachedEndAsync_AfterOpening_MarksRead()
        {
            await using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                await service.RecordOpenAsync(ReaderId, 1, isPrivate: false);

                Assert.That(await service.MarkReachedEndAsync(ReaderId, 1), Is.True);
            }

            await using var verify = _database.CreateContext();
            var read = await verify.EpisodeReads.SingleAsync();
            Assert.That(read.ReachedEnd, Is.True);
            Assert.That(read.ReachedEndAt, Is.Not.Null);
        }

        [Test]
        public async Task MarkReachedEndAsync_WithoutOpening_DoesNotCreateRecord()
        {
            await using (var context = _database.CreateContext())
            {
                Assert.That(await CreateService(context).MarkReachedEndAsync(ReaderId, 2), Is.False);
                Assert.That(await CreateService(context).MarkReachedEndAsync(ReaderId, 999), Is.False);
            }

            await using var verify = _database.CreateContext();
            Assert.That(await verify.EpisodeReads.AnyAsync(), Is.False);
        }

        // 私人房間的閱讀另存一筆；改成公開以後重新讀到結尾，才有公開的那一筆（Issue #488）
        [Test]
        public async Task MarkReachedEndAsync_WhenPrivateNovelBecomesPublic_KeepsSeparateRecords()
        {
            await SetVisibilityAsync(NovelVisibility.MembersOnly);
            await using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.RecordOpenAsync(MemberId, 1, isPrivate: true);
            Assert.That(await service.MarkReachedEndAsync(MemberId, 1), Is.True);

            await SetVisibilityAsync(NovelVisibility.Public);
            Assert.That(await service.MarkReachedEndAsync(MemberId, 1), Is.False, "公開後還沒重新打開過");
            await service.RecordOpenAsync(MemberId, 1, isPrivate: false);
            Assert.That(await GetReadsAsync(), Is.EqualTo(new[] { (true, true), (false, false) }));

            Assert.That(await service.MarkReachedEndAsync(MemberId, 1), Is.True);
            Assert.That(await GetReadsAsync(), Is.EqualTo(new[] { (true, true), (false, true) }));
        }

        /// <summary>
        /// 私人房間只有作者與成員的閱讀算數；就算有紀錄，離開的成員與沒有加入的管理者也不能標記
        /// </summary>
        /// <param name="profileId">會員</param>
        /// <param name="expected">能不能標記讀完</param>
        [TestCase(ReaderId, true)]
        [TestCase(MemberId, true)]
        [TestCase(OutsiderId, false)]
        public async Task MarkReachedEndAsync_InPrivateNovel_AcceptsOnlyAuthorAndMembers(string profileId, bool expected)
        {
            await SetVisibilityAsync(NovelVisibility.MembersOnly);
            await using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.RecordOpenAsync(profileId, 1, isPrivate: true);

            Assert.That(await service.MarkReachedEndAsync(profileId, 1), Is.EqualTo(expected));
        }

        /// <summary>
        /// 改變測試小說的可見度
        /// </summary>
        /// <param name="visibility">可見度</param>
        private async Task SetVisibilityAsync(NovelVisibility visibility)
        {
            await using var context = _database.CreateContext();
            await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, visibility));
        }

        /// <summary>
        /// 依新增順序讀出所有閱讀紀錄
        /// </summary>
        /// <returns>是不是在私人房間讀的、有沒有讀完</returns>
        private async Task<(bool IsPrivate, bool ReachedEnd)[]> GetReadsAsync()
        {
            await using var context = _database.CreateContext();
            var reads = await context.EpisodeReads.OrderBy(r => r.Id).ToListAsync();
            return reads.Select(r => (r.IsPrivate, r.ReachedEnd)).ToArray();
        }

        private static EpisodeReadService CreateService(ApplicationDbContext context) =>
            new(context, NullLogger<EpisodeReadService>.Instance);
    }
}
