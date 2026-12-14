using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 主線與支線（Issue #340）：定位的權限與檢查、主線章節末尾的支線、支線頁的提醒、刪除主線章節
    /// </summary>
    [TestFixture]
    public class SideStoryServiceTests
    {
        private const string AuthorId = "author";
        private const string OtherId = "other";

        /// <summary>
        /// 主線小說，章節 11、12、13
        /// </summary>
        private const int MainLineId = 1;

        /// <summary>
        /// 支線小說
        /// </summary>
        private const int SideId = 2;

        /// <summary>
        /// 別的系列的小說，章節 31
        /// </summary>
        private const int OtherSeriesNovelId = 3;

        private SqliteTestDatabase _database = null!;
        private int _seriesId;
        private int _otherSeriesId;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            AddProfile(context, AuthorId, 1);
            AddProfile(context, OtherId, 2);
            var series = new Series { ProfileId = AuthorId, Title = "中土世界", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            var otherSeries = new Series { ProfileId = AuthorId, Title = "另一個世界", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.AddRange(series, otherSeries);
            await context.SaveChangesAsync();
            _seriesId = series.SeriesId;
            _otherSeriesId = otherSeries.SeriesId;

            AddNovel(context, MainLineId, _seriesId, NovelSeriesRole.MainLine);
            AddNovel(context, SideId, _seriesId, NovelSeriesRole.CanonSideStory);
            AddNovel(context, OtherSeriesNovelId, _otherSeriesId, NovelSeriesRole.MainLine);
            AddEpisode(context, 11, MainLineId);
            AddEpisode(context, 12, MainLineId);
            AddEpisode(context, 13, MainLineId);
            AddEpisode(context, 21, SideId);
            AddEpisode(context, 31, OtherSeriesNovelId);
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task UpdatePlacementAsync_WithMainLineEpisode_SavesSideStory()
        {
            using (var context = _database.CreateContext())
            {
                var result = await new SideStoryService(context).UpdatePlacementAsync(
                    AuthorId,
                    _seriesId,
                    SideId,
                    new SeriesPlacementInput
                    {
                        Role = NovelSeriesRole.IfStory,
                        Status = SideStoryStatus.Recruiting,
                        AnchorEpisodeId = 12,
                        AnchorNote = " 第一部結束後三年 ",
                    });
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            }

            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.SeriesRole, Is.EqualTo(NovelSeriesRole.IfStory));
            Assert.That(novel.SideStoryStatus, Is.EqualTo(SideStoryStatus.Recruiting));
            Assert.That(novel.AnchorEpisodeID, Is.EqualTo(12));
            Assert.That(novel.AnchorNote, Is.EqualTo("第一部結束後三年"));
        }

        [Test]
        public async Task UpdatePlacementAsync_WithEpisodeOfOtherSeries_Fails()
        {
            using var context = _database.CreateContext();

            var result = await new SideStoryService(context).UpdatePlacementAsync(
                AuthorId,
                _seriesId,
                SideId,
                new SeriesPlacementInput { Role = NovelSeriesRole.CanonSideStory, AnchorEpisodeId = 31 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task UpdatePlacementAsync_WithEpisodeOfSideStory_Fails()
        {
            await SetPlacementAsync(MainLineId, NovelSeriesRole.CanonSideStory, null, null);
            using var context = _database.CreateContext();

            // 主線改成支線後，它的章節就不能再被掛載
            var result = await new SideStoryService(context).UpdatePlacementAsync(
                AuthorId,
                _seriesId,
                SideId,
                new SeriesPlacementInput { Role = NovelSeriesRole.CanonSideStory, AnchorEpisodeId = 12 });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task UpdatePlacementAsync_WhenKeepingAnchorOfFormerMainLine_KeepsIt()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, null);
            await SetPlacementAsync(MainLineId, NovelSeriesRole.IfStory, null, null);
            using (var context = _database.CreateContext())
            {
                var service = new SideStoryService(context);
                var form = await service.GetPlacementFormAsync(AuthorId, _seriesId, SideId);
                Assert.That(form.KeptAnchorLabel, Does.Contain("第12集"));

                // 只改狀態、保留目前的章節：那部小說暫時不是主線也不清掉
                var result = await service.UpdatePlacementAsync(
                    AuthorId,
                    _seriesId,
                    SideId,
                    new SeriesPlacementInput { Role = NovelSeriesRole.CanonSideStory, Status = SideStoryStatus.Recruiting, AnchorEpisodeId = 12 });
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            }

            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.AnchorEpisodeID, Is.EqualTo(12));
            Assert.That(novel.SideStoryStatus, Is.EqualTo(SideStoryStatus.Recruiting));
        }

        [Test]
        public async Task UpdatePlacementAsync_WithCompletedStatus_Fails()
        {
            using (var context = _database.CreateContext())
            {
                var result = await new SideStoryService(context).UpdatePlacementAsync(
                    AuthorId,
                    _seriesId,
                    SideId,
                    new SeriesPlacementInput { Role = NovelSeriesRole.CanonSideStory, Status = SideStoryStatus.Completed });
                Assert.That(result.Succeeded, Is.False);
            }

            // 完結只由小說的「完結」決定，作品定位不存已完結
            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.SideStoryStatus, Is.EqualTo(SideStoryStatus.InProgress));
        }

        [Test]
        public async Task UpdatePlacementAsync_WhenNotOwner_Fails()
        {
            using var context = _database.CreateContext();

            var result = await new SideStoryService(context).UpdatePlacementAsync(
                OtherId,
                _seriesId,
                SideId,
                new SeriesPlacementInput { Role = NovelSeriesRole.MainLine });

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task UpdatePlacementAsync_WhenMainLine_ClearsSideStoryFields()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, "說明");
            using (var context = _database.CreateContext())
            {
                var result = await new SideStoryService(context).UpdatePlacementAsync(
                    AuthorId,
                    _seriesId,
                    SideId,
                    new SeriesPlacementInput { Role = NovelSeriesRole.MainLine, Status = SideStoryStatus.Completed, AnchorEpisodeId = 12, AnchorNote = "x" });
                Assert.That(result.Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.SeriesRole, Is.EqualTo(NovelSeriesRole.MainLine));
            Assert.That(novel.AnchorEpisodeID, Is.Null);
            Assert.That(novel.AnchorNote, Is.Null);
        }

        [Test]
        public async Task GetPlacementFormAsync_ListsMainLineEpisodesOfSameSeries()
        {
            using var context = _database.CreateContext();

            var form = await new SideStoryService(context).GetPlacementFormAsync(AuthorId, _seriesId, SideId);

            Assert.That(form, Is.Not.Null);
            Assert.That(form.MainLines.Select(m => m.NovelId), Is.EqualTo(new[] { MainLineId }));
            Assert.That(form.MainLines[0].Episodes.Select(e => (e.EpisodeId, e.Number)), Is.EqualTo(new[] { (11, 1), (12, 2), (13, 3) }));
        }

        [Test]
        public async Task GetEpisodeSideStoriesAsync_ListsOnlyVisibleSideStoriesOfSameSeries()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, "說明");
            using (var context = _database.CreateContext())
            {
                // 刪除的支線、別的系列的支線都不列出
                AddNovel(context, 4, _seriesId, NovelSeriesRole.IfStory, anchorEpisodeId: 12, isDeleted: true);
                AddNovel(context, 5, _otherSeriesId, NovelSeriesRole.IfStory, anchorEpisodeId: 12);
                await context.SaveChangesAsync();
            }

            using var read = _database.CreateContext();
            var stories = await new SideStoryService(read).GetEpisodeSideStoriesAsync(12);

            Assert.That(stories.Select(s => s.NovelId), Is.EqualTo(new[] { SideId }));
            Assert.That(stories[0].AnchorNote, Is.EqualTo("說明"));
        }

        [Test]
        public async Task GetEpisodeSideStoriesAsync_WhenEpisodeIsNotMainLine_ReturnsEmpty()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, null);
            await SetPlacementAsync(MainLineId, NovelSeriesRole.IfStory, null, null);
            using var context = _database.CreateContext();

            var stories = await new SideStoryService(context).GetEpisodeSideStoriesAsync(12);

            Assert.That(stories, Is.Empty);
        }

        [Test]
        public async Task GetNoticeAsync_WithAnchor_ReturnsEpisodeNumber()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 13, "說明");
            using (var context = _database.CreateContext())
            {
                // 刪除的章節不算章數
                var deleted = await context.Episodes.SingleAsync(e => e.EpisodeID == 11);
                deleted.IsDeleted = true;
                await context.SaveChangesAsync();
            }

            using var read = _database.CreateContext();
            var notice = await new SideStoryService(read).GetNoticeAsync(SideId);

            Assert.That(notice, Is.Not.Null);
            Assert.That(notice.Anchor!.EpisodeId, Is.EqualTo(13));
            Assert.That(notice.Anchor.Number, Is.EqualTo(2));
            Assert.That(notice.Anchor.NovelId, Is.EqualTo(MainLineId));
            Assert.That(notice.AnchorNote, Is.EqualTo("說明"));
        }

        [Test]
        public async Task GetNoticeAsync_WhenNovelEnded_ReturnsCompleted()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, null);
            await SetEndAsync(SideId, SideStoryStatus.Recruiting, end: true);
            using var context = _database.CreateContext();
            var service = new SideStoryService(context);

            var notice = await service.GetNoticeAsync(SideId);
            var stories = await service.GetEpisodeSideStoriesAsync(12);
            var form = await service.GetPlacementFormAsync(AuthorId, _seriesId, SideId);

            Assert.That(notice!.Status, Is.EqualTo(SideStoryStatus.Completed));
            Assert.That(stories.Single().Status, Is.EqualTo(SideStoryStatus.Completed));
            // 表單保留完結前的狀態，取消完結後回到招募中
            Assert.That(form.IsEnded, Is.True);
            Assert.That(form.Current.Status, Is.EqualTo(SideStoryStatus.Recruiting));
        }

        [Test]
        public async Task GetNoticeAsync_WhenStoredCompletedButNovelNotEnded_ReturnsInProgress()
        {
            await SetEndAsync(SideId, SideStoryStatus.Completed, end: false);
            using var context = _database.CreateContext();
            var service = new SideStoryService(context);

            var notice = await service.GetNoticeAsync(SideId);
            var form = await service.GetPlacementFormAsync(AuthorId, _seriesId, SideId);

            Assert.That(notice!.Status, Is.EqualTo(SideStoryStatus.InProgress));
            Assert.That(form.IsEnded, Is.False);
            Assert.That(form.Current.Status, Is.EqualTo(SideStoryStatus.InProgress));
        }

        [Test]
        public async Task GetNoticeAsync_WhenMainLine_ReturnsNull()
        {
            using var context = _database.CreateContext();

            var notice = await new SideStoryService(context).GetNoticeAsync(MainLineId);

            Assert.That(notice, Is.Null);
        }

        [Test]
        public async Task ClearAnchorsForEpisodeAsync_KeepsNote()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 12, "說明");
            using (var context = _database.CreateContext())
            {
                var updated = await new SideStoryService(context).ClearAnchorsForEpisodeAsync(12);
                Assert.That(updated, Is.EqualTo(1));
            }

            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.AnchorEpisodeID, Is.Null);
            Assert.That(novel.AnchorNote, Is.EqualTo("說明"));
        }

        [Test]
        public async Task ClearAnchorsForNovelAsync_ClearsAnchorsOnAnyEpisode()
        {
            await SetPlacementAsync(SideId, NovelSeriesRole.CanonSideStory, 13, "說明");
            using (var context = _database.CreateContext())
            {
                await new SideStoryService(context).ClearAnchorsForNovelAsync(MainLineId);
            }

            using var check = _database.CreateContext();
            var novel = await check.Novels.SingleAsync(n => n.NovelID == SideId);
            Assert.That(novel.AnchorEpisodeID, Is.Null);
            Assert.That(novel.AnchorNote, Is.EqualTo("說明"));
        }

        [Test]
        public async Task GetSeriesPageAsync_SplitsMainLineAndSideStories()
        {
            using var context = _database.CreateContext();

            var page = await new SeriesService(context).GetSeriesPageAsync(_seriesId);

            Assert.That(page.MainLineNovels.Select(n => n.Id), Is.EqualTo(new[] { MainLineId }));
            Assert.That(page.SideStories.Select(n => n.Id), Is.EqualTo(new[] { SideId }));
            Assert.That(page.SideStories[0].Role, Is.EqualTo(NovelSeriesRole.CanonSideStory));
        }

        [Test]
        public async Task GetSeriesPageAsync_WhenSideStoryEnded_ShowsCompleted()
        {
            await SetEndAsync(SideId, SideStoryStatus.InProgress, end: true);
            using var context = _database.CreateContext();

            var page = await new SeriesService(context).GetSeriesPageAsync(_seriesId);

            Assert.That(page.SideStories.Single().Status, Is.EqualTo(SideStoryStatus.Completed));
        }

        /// <summary>
        /// 直接設定小說的完結與存檔的支線狀態
        /// </summary>
        private async Task SetEndAsync(int novelId, SideStoryStatus storedStatus, bool end)
        {
            using var context = _database.CreateContext();
            var novel = await context.Novels.SingleAsync(n => n.NovelID == novelId);
            novel.SideStoryStatus = storedStatus;
            novel.End = end;
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 直接改小說的定位（略過服務的檢查）
        /// </summary>
        private async Task SetPlacementAsync(int novelId, NovelSeriesRole role, int? anchorEpisodeId, string? note)
        {
            using var context = _database.CreateContext();
            var novel = await context.Novels.SingleAsync(n => n.NovelID == novelId);
            novel.SeriesRole = role;
            novel.AnchorEpisodeID = anchorEpisodeId;
            novel.AnchorNote = note;
            await context.SaveChangesAsync();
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
        /// 建立作者的小說
        /// </summary>
        private static void AddNovel(
            ApplicationDbContext context,
            int id,
            int seriesId,
            NovelSeriesRole role,
            int? anchorEpisodeId = null,
            bool isDeleted = false)
        {
            context.Novels.Add(new Novel
            {
                NovelID = id,
                Title = $"小說{id}",
                Introduction = "介紹介紹介紹",
                ProfileID = AuthorId,
                SeriesId = seriesId,
                SeriesRole = role,
                AnchorEpisodeID = anchorEpisodeId,
                IsDeleted = isDeleted,
                CreateTime = DateTime.Now.AddDays(-10 + id),
                UpdateTime = DateTime.Now,
            });
        }

        /// <summary>
        /// 建立已發布的章節
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                NovelID = novelId,
                Title = $"第{id}集",
                Content = "內容",
                OwnerID = AuthorId,
                UpdateTime = DateTime.Now,
            });
        }
    }
}
