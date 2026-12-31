using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 系列與續作（Issue #241）：權限、前作的限制、續作串的位置與導覽、刪除系列
    /// </summary>
    [TestFixture]
    public class SeriesServiceTests
    {
        private const string AuthorId = "author";
        private const string OtherId = "other";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            AddProfile(context, AuthorId, 1);
            AddProfile(context, OtherId, 2);
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task ResolveAsync_WithNewSeriesTitle_AddsSeries()
        {
            using var context = _database.CreateContext();
            var service = new SeriesService(context);

            var result = await service.ResolveAsync(
                RecommendationContentType.Novel,
                AuthorId,
                null,
                new SeriesFieldsInput { SeriesId = SeriesFieldsInput.NewSeriesValue, NewSeriesTitle = " 中土世界 " });

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.NewSeries!.Title, Is.EqualTo("中土世界"));
            Assert.That(result.NewSeries.ProfileId, Is.EqualTo(AuthorId));
        }

        [Test]
        public async Task ResolveAsync_WithOtherAuthorsSeries_Fails()
        {
            var seriesId = await SeedSeriesAsync(OtherId, "別人的系列");
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, null, new SeriesFieldsInput { SeriesId = seriesId });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task ResolveAsync_WithOtherAuthorsPrequel_Fails()
        {
            await SeedNovelsAsync(OtherId, (100, null));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, null, new SeriesFieldsInput { PrequelId = 100 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task ResolveAsync_WhenPrequelAlreadyHasSequel_Fails()
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, null));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 3, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("已經有續作"));
        }

        [Test]
        public async Task ResolveAsync_WhenPrequelIsCurrentSequel_KeepsIt()
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 2, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.PrequelId, Is.EqualTo(1));
        }

        [Test]
        public async Task ResolveAsync_WhenPrequelIsOwnSequel_FailsWithCycle()
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 1, new SeriesFieldsInput { PrequelId = 3 });

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("續作設成前作"));
        }

        [Test]
        public async Task ResolveAsync_WithAnnouncementAsPrequel_Fails()
        {
            await SeedArticlesAsync(AuthorId, (50, null, ArticleType.Announcement));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Article, AuthorId, null, new SeriesFieldsInput { PrequelId = 50 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task GetFieldsAsync_WhenCurrentPrequelIsDeleted_KeepsItAsOption()
        {
            // 1 → 2（已刪除）→ 3：編輯 3 時，已刪除的 2 仍是選項，存檔不會切斷續作串
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2));
            await MarkNovelAsync(2, deleted: true);
            using var context = _database.CreateContext();
            var service = new SeriesService(context);

            var fields = await service.GetFieldsAsync(RecommendationContentType.Novel, AuthorId, 3, new SeriesFieldsInput { PrequelId = 2 });
            var result = await service.ResolveAsync(RecommendationContentType.Novel, AuthorId, 3, new SeriesFieldsInput { PrequelId = 2 });

            Assert.That(fields.Prequels.Single(p => p.Id == 2).Title, Does.Contain("已刪除"));
            Assert.That(result.Succeeded, Is.True);
        }

        [Test]
        public async Task ResolveAsync_WithDeletedPrequelThatIsNotCurrent_Fails()
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, null));
            await MarkNovelAsync(1, deleted: true);
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 2, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task ResolveAsync_WhenSequelWasDeleted_FreesTheSlot()
        {
            // 1 → 2，2 刪除後重新發表：新的作品可以接在 1 後面，2 不再接在 1 後面
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, null));
            await MarkNovelAsync(2, deleted: true);
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 3, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(result.Succeeded, Is.True);
            using var check = _database.CreateContext();
            Assert.That((await check.Novels.SingleAsync(n => n.NovelID == 2)).PrequelNovelId, Is.Null);
        }

        [Test]
        public async Task ResolveAsync_WhenDeletedSequelStillLinksLaterWork_KeepsSlotTaken()
        {
            // 1 → 2（已刪除）→ 3：2 負責把 1 和 3 接起來，不能讓 4 插到 1 後面
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2), (4, null));
            await MarkNovelAsync(2, deleted: true);
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).ResolveAsync(
                RecommendationContentType.Novel, AuthorId, 4, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task GetFieldsAsync_ForWork_ExcludesSelfDescendantsAndWorksWithSequel()
        {
            // 1 → 2 → 3，另有獨立的 4；編輯 2 時，只能選 1（目前的前作）和 4
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2), (4, null));
            await SeedNovelsAsync(OtherId, (100, null));
            using var context = _database.CreateContext();

            var fields = await new SeriesService(context).GetFieldsAsync(
                RecommendationContentType.Novel, AuthorId, 2, new SeriesFieldsInput { PrequelId = 1 });

            Assert.That(fields.Prequels.Select(p => p.Id).Order(), Is.EqualTo(new[] { 1, 4 }));
        }

        [Test]
        public async Task GetWorkInfoAsync_WhenMiddleWorkIsDeleted_SkipsIt()
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2));
            await MarkNovelAsync(2, deleted: true);
            using var context = _database.CreateContext();

            var info = await new SeriesService(context).GetWorkInfoAsync(RecommendationContentType.Novel, 3);

            Assert.That(info.Position, Is.EqualTo(2));
            Assert.That(info.ChainLength, Is.EqualTo(2));
            Assert.That(info.Prequel!.Id, Is.EqualTo(1));
            Assert.That(info.Sequel, Is.Null);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task GetWorkInfoAsync_WhenNextWorkIsHidden_SkipsIt(bool isBlocked, bool isPrivate)
        {
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, 2));
            await MarkNovelAsync(2, blocked: isBlocked, isPrivate: isPrivate);
            using var context = _database.CreateContext();

            var info = await new SeriesService(context).GetWorkInfoAsync(RecommendationContentType.Novel, 1);

            Assert.That(info.Position, Is.EqualTo(1));
            Assert.That(info.Sequel!.Id, Is.EqualTo(3));
        }

        [Test]
        public async Task GetWorkInfoAsync_WithSeries_ListsOtherWorksOutsideChain()
        {
            var seriesId = await SeedSeriesAsync(AuthorId, "中土世界");
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1), (3, null));
            await SeedArticlesAsync(AuthorId, (20, null, ArticleType.General));
            await AssignAsync(seriesId, novelIds: [1, 2, 3], articleIds: [20]);
            using var context = _database.CreateContext();

            var info = await new SeriesService(context).GetWorkInfoAsync(RecommendationContentType.Novel, 1);

            Assert.That(info.Series!.Title, Is.EqualTo("中土世界"));
            Assert.That(info.OtherWorks.Select(w => (w.Type, w.Id)), Is.EquivalentTo(new[]
            {
                (RecommendationContentType.Novel, 3),
                (RecommendationContentType.Article, 20),
            }));
        }

        [Test]
        public async Task GetChainPositionsAsync_WithMixedWorks_ReturnsOnlyChainMembers()
        {
            await SeedArticlesAsync(AuthorId, (1, null, ArticleType.General), (2, 1, ArticleType.General), (3, null, ArticleType.General));
            using var context = _database.CreateContext();

            var positions = await new SeriesService(context).GetChainPositionsAsync(RecommendationContentType.Article, [1, 2, 3]);

            Assert.That(positions, Is.EquivalentTo(new[]
            {
                new System.Collections.Generic.KeyValuePair<int, int>(1, 1),
                new System.Collections.Generic.KeyValuePair<int, int>(2, 2),
            }));
        }

        [Test]
        public async Task GetSeriesPageAsync_WithChain_KeepsChainTogether()
        {
            var seriesId = await SeedSeriesAsync(AuthorId, "中土世界");
            var now = DateTime.Now;
            // 精靈寶鑽（最早）、魔戒 1（第二早）、哈比人（第三）、魔戒 2（最晚）
            await SeedNovelsAsync(AuthorId, (1, null), (2, null), (3, null), (4, 2));
            await SetCreateTimeAsync((1, now.AddDays(-40)), (2, now.AddDays(-30)), (3, now.AddDays(-20)), (4, now.AddDays(-10)));
            await AssignAsync(seriesId, novelIds: [1, 2, 3, 4], articleIds: []);
            using var context = _database.CreateContext();

            var page = await new SeriesService(context).GetSeriesPageAsync(seriesId);

            Assert.That(page!.Novels.Select(n => n.Id), Is.EqualTo(new[] { 1, 2, 4, 3 }));
            Assert.That(page.Novels.Select(n => n.ChainPosition), Is.EqualTo(new[] { 0, 1, 2, 0 }));
        }

        [Test]
        public async Task AddWorksAsync_WithOtherAuthorsWork_IgnoresIt()
        {
            var seriesId = await SeedSeriesAsync(AuthorId, "系列");
            await SeedNovelsAsync(AuthorId, (1, null));
            await SeedNovelsAsync(OtherId, (100, null));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).AddWorksAsync(AuthorId, seriesId, [1, 100], []);

            Assert.That(result.Succeeded, Is.True);
            using var check = _database.CreateContext();
            Assert.That(await check.Novels.Where(n => n.SeriesId == seriesId).Select(n => n.NovelID).ToListAsync(), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task AddWorksAsync_ToOtherAuthorsSeries_Fails()
        {
            var seriesId = await SeedSeriesAsync(OtherId, "別人的系列");
            await SeedNovelsAsync(AuthorId, (1, null));
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).AddWorksAsync(AuthorId, seriesId, [1], []);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task DeleteAsync_WithWorks_KeepsWorksAndSequels()
        {
            var seriesId = await SeedSeriesAsync(AuthorId, "系列");
            await SeedNovelsAsync(AuthorId, (1, null), (2, 1));
            await AssignAsync(seriesId, novelIds: [1, 2], articleIds: []);
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).DeleteAsync(AuthorId, seriesId);

            Assert.That(result.Succeeded, Is.True);
            using var check = _database.CreateContext();
            var novels = await check.Novels.OrderBy(n => n.NovelID).ToListAsync();
            Assert.That(novels, Has.Count.EqualTo(2));
            Assert.That(novels.All(n => n.SeriesId == null && !n.IsDeleted), Is.True);
            Assert.That(novels[1].PrequelNovelId, Is.EqualTo(1));
            Assert.That((await check.Series.SingleAsync()).IsDeleted, Is.True);
        }

        [Test]
        public async Task DeleteAsync_ByOtherAuthor_Fails()
        {
            var seriesId = await SeedSeriesAsync(AuthorId, "系列");
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).DeleteAsync(OtherId, seriesId);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task CreateAsync_WithDuplicateTitle_Fails()
        {
            await SeedSeriesAsync(AuthorId, "系列");
            using var context = _database.CreateContext();

            var result = await new SeriesService(context).CreateAsync(AuthorId, "系列", null);

            Assert.That(result.Succeeded, Is.False);
        }

        /// <summary>
        /// 建立帳號與個人檔案
        /// </summary>
        private static void AddProfile(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }

        /// <summary>
        /// 建立系列
        /// </summary>
        private async Task<int> SeedSeriesAsync(string ownerId, string title)
        {
            using var context = _database.CreateContext();
            var series = new Series { ProfileId = ownerId, Title = title, CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.Add(series);
            await context.SaveChangesAsync();
            return series.SeriesId;
        }

        /// <summary>
        /// 依序建立小說；前作要先建立
        /// </summary>
        private async Task SeedNovelsAsync(string ownerId, params (int Id, int? PrequelId)[] novels)
        {
            using var context = _database.CreateContext();
            foreach (var (id, prequelId) in novels)
            {
                context.Novels.Add(new Novel
                {
                    NovelID = id,
                    Title = $"小說{id}",
                    Introduction = "介紹介紹介紹",
                    ProfileID = ownerId,
                    PrequelNovelId = prequelId,
                    CreateTime = DateTime.Now.AddDays(-id),
                    UpdateTime = DateTime.Now.AddDays(-id),
                });
                await context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// 依序建立文章；前作要先建立
        /// </summary>
        private async Task SeedArticlesAsync(string ownerId, params (int Id, int? PrequelId, ArticleType Type)[] articles)
        {
            using var context = _database.CreateContext();
            foreach (var (id, prequelId, type) in articles)
            {
                context.Articles.Add(new Article
                {
                    ArticleID = id,
                    Title = $"文章{id}",
                    Content = "內容",
                    ProfileID = ownerId,
                    Type = type,
                    PrequelArticleId = prequelId,
                    CreateTime = DateTime.Now.AddDays(-id),
                    UpdateTime = DateTime.Now.AddDays(-id),
                });
                await context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// 把小說標記為刪除或封鎖
        /// </summary>
        private async Task MarkNovelAsync(int id, bool deleted = false, bool blocked = false, bool isPrivate = false)
        {
            using var context = _database.CreateContext();
            var novel = await context.Novels.SingleAsync(n => n.NovelID == id);
            novel.IsDeleted = deleted;
            novel.Block = blocked;
            novel.Visibility = isPrivate ? NovelVisibility.MembersOnly : NovelVisibility.Public;
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 設定小說的發布時間
        /// </summary>
        private async Task SetCreateTimeAsync(params (int Id, DateTime CreateTime)[] times)
        {
            using var context = _database.CreateContext();
            foreach (var (id, createTime) in times)
            {
                (await context.Novels.SingleAsync(n => n.NovelID == id)).CreateTime = createTime;
            }

            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 直接把作品放進系列（不經過服務）
        /// </summary>
        private async Task AssignAsync(int seriesId, int[] novelIds, int[] articleIds)
        {
            using var context = _database.CreateContext();
            foreach (var novel in context.Novels.Where(n => novelIds.Contains(n.NovelID)))
            {
                novel.SeriesId = seriesId;
            }

            foreach (var article in context.Articles.Where(a => articleIds.Contains(a.ArticleID)))
            {
                article.SeriesId = seriesId;
            }

            await context.SaveChangesAsync();
        }
    }
}
