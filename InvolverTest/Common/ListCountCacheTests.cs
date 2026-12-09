using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;

using Involver.Common;

using InvolverTest.Infrastructure;

using Microsoft.Extensions.Caching.Memory;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 列表總數的短暫快取：哪些情況可以快取，以及快取期間不再查詢資料庫（Issue #357）
    /// </summary>
    [TestFixture]
    public class ListCountCacheTests
    {
        private SqliteTestDatabase _database = null!;
        private MemoryCache _cache = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _cache = new MemoryCache(new MemoryCacheOptions());
            using var context = _database.CreateContext();
            AddProfiles(context, 1, 2);
        }

        [TearDown]
        public void TearDown()
        {
            _cache.Dispose();
            _database.Dispose();
        }

        [Test]
        public void BuildKey_WhenAnonymousWithoutSearch_ReturnsAnonymousKey()
        {
            var key = ListCountCache.BuildKey("articles", null, null, canSeeBlocked: false, currentUserId: null);

            Assert.That(key, Is.EqualTo("ListCount:articles:anonymous:all"));
        }

        [Test]
        public void BuildKey_WhenCategoryFiltered_IncludesCategoryId()
        {
            var key = ListCountCache.BuildKey("novels", "", 7, canSeeBlocked: false, currentUserId: null);

            Assert.That(key, Is.EqualTo("ListCount:novels:anonymous:7"));
        }

        [Test]
        public void BuildKey_WhenManager_ReturnsManagersKey()
        {
            var key = ListCountCache.BuildKey("articles", null, null, canSeeBlocked: true, currentUserId: "admin");

            Assert.That(key, Is.EqualTo("ListCount:articles:managers:all"));
        }

        [Test]
        public void BuildKey_WhenSearching_ReturnsNull()
        {
            var key = ListCountCache.BuildKey("articles", "test", null, canSeeBlocked: false, currentUserId: null);

            Assert.That(key, Is.Null);
        }

        [Test]
        public void BuildKey_WhenSignedInMember_ReturnsNull()
        {
            // 一般會員看得到自己被封鎖的作品，總數因人而異
            var key = ListCountCache.BuildKey("articles", null, null, canSeeBlocked: false, currentUserId: "reader");

            Assert.That(key, Is.Null);
        }

        [Test]
        public async Task GetOrCountAsync_WhenCached_DoesNotCountAgain()
        {
            using var context = _database.CreateContext();
            var first = await ListCountCache.GetOrCountAsync(_cache, "key", context.Profiles, CancellationToken.None);

            AddProfiles(context, 3);
            var second = await ListCountCache.GetOrCountAsync(_cache, "key", context.Profiles, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.EqualTo(2));
                Assert.That(second, Is.EqualTo(2), "快取期間沿用第一次的總數");
            });
        }

        [Test]
        public async Task GetOrCountAsync_WhenKeyIsNull_CountsEveryTime()
        {
            using var context = _database.CreateContext();
            var first = await ListCountCache.GetOrCountAsync(_cache, null, context.Profiles, CancellationToken.None);

            AddProfiles(context, 3);
            var second = await ListCountCache.GetOrCountAsync(_cache, null, context.Profiles, CancellationToken.None);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.EqualTo(2));
                Assert.That(second, Is.EqualTo(3));
                Assert.That(_cache.Count, Is.Zero, "不能快取時不寫入快取");
            });
        }

        /// <summary>
        /// 新增測試用的使用者與個人資料
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="seqNos">每位使用者的序號，也用來組成 ID</param>
        private static void AddProfiles(ApplicationDbContext context, params int[] seqNos)
        {
            foreach (var seqNo in seqNos)
            {
                var id = $"user{seqNo}";
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
            }

            context.SaveChanges();
        }
    }
}
