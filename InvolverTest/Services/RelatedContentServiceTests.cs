using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using NUnit.Framework;


namespace InvolverTest.Services
{
    /// <summary>
    /// 作品詳細頁的推薦創作：讀排程算好的相似作品，不夠時用相同標籤的作品補滿
    /// </summary>
    [TestFixture]
    public class RelatedContentServiceTests
    {
        private static readonly DateTime Now = DateTime.Now;

        private SqliteTestDatabase _database = null!;

        private int _seriesId;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
            context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", SeqNo = 1, EnrollmentDate = Now.AddYears(-1) });
            var series = new Series { ProfileId = "author", Title = "系列", CreateTime = Now, UpdateTime = Now };
            context.Series.Add(series);
            context.SaveChanges();
            _seriesId = series.SeriesId;

            var fantasy = new Tag { Name = "奇幻", NormalizedName = "奇幻", IsCategory = true };
            var romance = new Tag { Name = "愛情", NormalizedName = "愛情", IsCategory = true };

            AddNovel(context, 1, "來源", totalViews: 0, seriesId: _seriesId).Tags = [fantasy];
            AddNovel(context, 2, "相似一", totalViews: 10).Tags = [romance];
            AddNovel(context, 3, "已刪除", totalViews: 1000, isDeleted: true).Tags = [fantasy];
            AddNovel(context, 4, "相似二", totalViews: 20).Tags = [romance];
            AddNovel(context, 5, "同標籤熱門", totalViews: 500).Tags = [fantasy];
            AddNovel(context, 6, "同標籤冷門", totalViews: 5).Tags = [fantasy];
            AddNovel(context, 7, "同系列", totalViews: 900, seriesId: _seriesId).Tags = [fantasy];
            AddNovel(context, 8, "不同標籤", totalViews: 800).Tags = [romance];
            AddNovel(context, 9, "沒有章節", totalViews: 700, withEpisode: false).Tags = [fantasy];
            AddNovel(context, 10, "已封鎖", totalViews: 600, block: true).Tags = [fantasy];
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetRelatedNovelsAsync_WithPrecomputedRows_KeepsRankAndSkipsDeleted()
        {
            await using (var context = _database.CreateContext())
            {
                AddRelated(context, 1, 4, rank: 0);
                AddRelated(context, 1, 3, rank: 1);
                AddRelated(context, 1, 2, rank: 2);
                await context.SaveChangesAsync();
            }

            await using var verify = _database.CreateContext();
            var result = await new RelatedContentService(verify).GetRelatedNovelsAsync(1, count: 2);

            Assert.That(result.Select(n => n.NovelID), Is.EqualTo(new[] { 4, 2 }));
        }

        [Test]
        public async Task GetRelatedNovelsAsync_WhenRowsAreNotEnough_FillsWithSameTagByViews()
        {
            await using (var context = _database.CreateContext())
            {
                AddRelated(context, 1, 4, rank: 0);
                await context.SaveChangesAsync();
            }

            await using var verify = _database.CreateContext();
            var result = await new RelatedContentService(verify).GetRelatedNovelsAsync(1, count: 5);

            // 排程算好的在前；補位只取同標籤、可以顯示、有章節、不同系列的作品，依總觀看數排序
            Assert.That(result.Select(n => n.NovelID), Is.EqualTo(new[] { 4, 5, 6 }));
        }

        [Test]
        public async Task GetRelatedNovelsAsync_WithoutRows_NeverReturnsItself()
        {
            await using var context = _database.CreateContext();
            var result = await new RelatedContentService(context).GetRelatedNovelsAsync(5);

            Assert.That(result.Select(n => n.NovelID), Does.Not.Contain(5));
            Assert.That(result.Select(n => n.NovelID), Is.EqualTo(new[] { 7, 6, 1 }));
        }

        [Test]
        public async Task GetRelatedNovelsAsync_Fallback_SkipsDirectSequelAndPendingTagMatches()
        {
            await using (var context = _database.CreateContext())
            {
                var pending = new Tag { Name = "待審", NormalizedName = "待審", Status = DataAccess.Common.TagStatus.Pending };
                var source = AddNovel(context, 20, "前作", totalViews: 0);
                source.Tags = [pending, context.Tags.Single(t => t.Name == "愛情")];
                var sequel = AddNovel(context, 21, "續作", totalViews: 9999);
                sequel.PrequelNovelId = 20;
                sequel.Tags = [context.Tags.Single(t => t.Name == "愛情")];
                AddNovel(context, 22, "只有待審標籤相同", totalViews: 8888).Tags = [pending];
                await context.SaveChangesAsync();
            }

            await using var verify = _database.CreateContext();
            var result = await new RelatedContentService(verify).GetRelatedNovelsAsync(20);

            // 只用正式標籤「愛情」補位：續作已經在系列區塊，待審標籤不算
            Assert.That(result.Select(n => n.NovelID), Is.EqualTo(new[] { 8, 4, 2 }));
        }

        /// <summary>
        /// 加入一筆排程算好的相似作品
        /// </summary>
        private static void AddRelated(ApplicationDbContext context, int contentId, int relatedId, int rank)
        {
            context.RelatedContents.Add(new RelatedContent
            {
                ContentType = RecommendationContentType.Novel,
                ContentId = contentId,
                RelatedContentId = relatedId,
                Rank = rank,
                Score = 1,
                Reason = "測試",
                ComputedAt = DateTime.UtcNow,
            });
        }

        /// <summary>
        /// 加入一部作品；預設有一個已發布的章節
        /// </summary>
        private static Novel AddNovel(
            ApplicationDbContext context,
            int id,
            string title,
            int totalViews,
            int? seriesId = null,
            bool isDeleted = false,
            bool block = false,
            bool withEpisode = true)
        {
            var novel = new Novel
            {
                NovelID = id,
                Title = title,
                Introduction = "介紹",
                ProfileID = "author",
                CreateTime = Now.AddDays(-30),
                UpdateTime = Now.AddDays(-id),
                TotalViews = totalViews,
                SeriesId = seriesId,
                IsDeleted = isDeleted,
                Block = block,
            };
            context.Novels.Add(novel);
            if (withEpisode)
            {
                context.Episodes.Add(new Episode
                {
                    EpisodeID = id,
                    Title = "第一章",
                    Content = "內容",
                    NovelID = id,
                    OwnerID = "author",
                    UpdateTime = Now.AddDays(-1),
                });
            }

            return novel;
        }
    }
}
