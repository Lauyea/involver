using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Services.ContentLists;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 清單與喜歡（Issue #286）：權限、重複加入與重複喜歡、稍後觀看只有一個、跳過已刪除與封鎖的作品
    /// </summary>
    [TestFixture]
    public class ContentListServiceTests
    {
        private const string OwnerId = "owner";
        private const string OtherId = "other";
        private const string AuthorId = "author";

        private const int NovelId = 1;
        private const int DeletedNovelId = 2;
        private const int BlockedNovelId = 3;
        private const int PrivateNovelId = 4;
        private const int ArticleId = 11;
        private const int AnnouncementId = 12;
        private const int FeedbackId = 13;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            AddProfile(context, OwnerId, 1);
            AddProfile(context, OtherId, 2);
            AddProfile(context, AuthorId, 3);
            AddNovel(context, NovelId);
            AddNovel(context, DeletedNovelId, isDeleted: true);
            AddNovel(context, BlockedNovelId, block: true);
            AddNovel(context, PrivateNovelId);
            context.NovelMembers.Add(new NovelMember { NovelId = PrivateNovelId, ProfileId = OwnerId, JoinedAt = DateTime.UtcNow });
            AddArticle(context, ArticleId, ArticleType.General);
            AddArticle(context, AnnouncementId, ArticleType.Announcement);
            AddArticle(context, FeedbackId, ArticleType.Feedback);
            context.SaveChanges();
            // 成員也不能把私人房間加入清單，否則公開的清單會露出作品標題
            context.Novels.Where(n => n.NovelID == PrivateNovelId).ExecuteUpdate(s => s.SetProperty(n => n.Visibility, NovelVisibility.MembersOnly));
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetOrCreateWatchLaterIdAsync_WhenCalledTwice_CreatesSingleList()
        {
            using (var context = _database.CreateContext())
            {
                var first = await new ContentListService(context).GetOrCreateWatchLaterIdAsync(OwnerId);
                var second = await new ContentListService(context).GetOrCreateWatchLaterIdAsync(OwnerId);
                Assert.That(second, Is.EqualTo(first));
            }

            using var check = _database.CreateContext();
            var lists = await check.ContentLists.Where(l => l.ProfileId == OwnerId).ToListAsync();
            Assert.That(lists, Has.Count.EqualTo(1));
            Assert.That(lists[0].Kind, Is.EqualTo(ContentListKind.WatchLater));
            Assert.That(lists[0].Visibility, Is.EqualTo(ContentListVisibility.Private));
        }

        [Test]
        public async Task SaveChanges_WithSecondWatchLater_ThrowsDbUpdateException()
        {
            using var context = _database.CreateContext();
            context.ContentLists.Add(NewList(OwnerId, ContentListKind.WatchLater));
            context.ContentLists.Add(NewList(OwnerId, ContentListKind.WatchLater));

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }

        [Test]
        public async Task UpdateAsync_OnWatchLater_ReturnsInvalid()
        {
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            var listId = await service.GetOrCreateWatchLaterIdAsync(OwnerId);

            var update = await service.UpdateAsync(OwnerId, listId, new ContentListInput { Title = "改名" });
            var delete = await service.DeleteAsync(OwnerId, listId);

            Assert.That(update.Status, Is.EqualTo(ContentListCommandStatus.Invalid));
            Assert.That(delete.Status, Is.EqualTo(ContentListCommandStatus.Invalid));
        }

        [Test]
        public async Task CreateAsync_WithBlankTitle_ReturnsInvalid()
        {
            using var context = _database.CreateContext();

            var result = await new ContentListService(context).CreateAsync(OwnerId, new ContentListInput { Title = "  " });

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.Invalid));
        }

        [Test]
        public async Task CreateAsync_WithoutVisibility_CreatesPrivateList()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = " 入坑推薦 ", Description = "  " });

            using var context = _database.CreateContext();
            var list = await context.ContentLists.SingleAsync(l => l.ContentListId == listId);
            Assert.That(list.Title, Is.EqualTo("入坑推薦"));
            Assert.That(list.Description, Is.Null);
            Assert.That(list.Kind, Is.EqualTo(ContentListKind.Custom));
            Assert.That(list.Visibility, Is.EqualTo(ContentListVisibility.Private));
        }

        [Test]
        public async Task GetListPageAsync_WhenPrivateListOfOtherUser_ReturnsNull()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "私人" });
            using var context = _database.CreateContext();
            var service = new ContentListService(context);

            Assert.That(await service.GetListPageAsync(listId, OtherId), Is.Null);
            Assert.That(await service.GetListPageAsync(listId, null), Is.Null);
            Assert.That((await service.GetListPageAsync(listId, OwnerId))!.IsOwner, Is.True);
        }

        [Test]
        public async Task GetListPageAsync_WhenPublicListOfOtherUser_ReturnsPage()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "公開", Visibility = ContentListVisibility.Public });
            using var context = _database.CreateContext();

            var page = await new ContentListService(context).GetListPageAsync(listId, null);

            Assert.That(page, Is.Not.Null);
            Assert.That(page!.IsOwner, Is.False);
        }

        [Test]
        public async Task AddItemAsync_ToPrivateListOfOtherUser_ReturnsNotFound()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "私人" });
            using var context = _database.CreateContext();
            var service = new ContentListService(context);

            var add = await service.AddItemAsync(OtherId, listId, RecommendationContentType.Novel, NovelId);
            var update = await service.UpdateAsync(OtherId, listId, new ContentListInput { Title = "搶走" });
            var delete = await service.DeleteAsync(OtherId, listId);

            Assert.That(add.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That(update.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That(delete.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That(await context.ContentListItems.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task AddItemAsync_ToPublicListOfOtherUser_ReturnsForbidden()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "公開", Visibility = ContentListVisibility.Public });
            using var context = _database.CreateContext();
            var service = new ContentListService(context);

            var add = await service.AddItemAsync(OtherId, listId, RecommendationContentType.Novel, NovelId);
            var delete = await service.DeleteAsync(OtherId, listId);

            Assert.That(add.Status, Is.EqualTo(ContentListCommandStatus.Forbidden));
            Assert.That(delete.Status, Is.EqualTo(ContentListCommandStatus.Forbidden));
            Assert.That(await context.ContentLists.AnyAsync(l => l.ContentListId == listId && !l.IsDeleted), Is.True);
        }

        [Test]
        public async Task AddItemAsync_WhenAlreadyInList_KeepsSingleItem()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            int? firstId;
            using (var context = _database.CreateContext())
            {
                firstId = (await new ContentListService(context).AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId)).Id;
            }

            using (var context = _database.CreateContext())
            {
                var second = await new ContentListService(context).AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId);
                Assert.That(second.Succeeded, Is.True);
                Assert.That(second.Id, Is.EqualTo(firstId));
            }

            using var check = _database.CreateContext();
            Assert.That(await check.ContentListItems.CountAsync(i => i.ContentListId == listId), Is.EqualTo(1));
        }

        [Test]
        public async Task SaveChanges_WithDuplicateItem_ThrowsDbUpdateException()
        {
            using var context = _database.CreateContext();
            var list = NewList(OwnerId, ContentListKind.Custom);
            context.ContentLists.Add(list);
            context.SaveChanges();
            context.ContentListItems.Add(new ContentListItem { ContentListId = list.ContentListId, ArticleId = ArticleId });
            context.ContentListItems.Add(new ContentListItem { ContentListId = list.ContentListId, ArticleId = ArticleId, SortOrder = 1 });

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }

        [TestCase(RecommendationContentType.Article, AnnouncementId)]
        [TestCase(RecommendationContentType.Article, FeedbackId)]
        [TestCase(RecommendationContentType.Novel, DeletedNovelId)]
        [TestCase(RecommendationContentType.Novel, BlockedNovelId)]
        [TestCase(RecommendationContentType.Novel, PrivateNovelId)]
        [TestCase(RecommendationContentType.Novel, 999)]
        public async Task AddItemAsync_WithUnavailableWork_ReturnsNotFound(RecommendationContentType type, int workId)
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            using var context = _database.CreateContext();

            var result = await new ContentListService(context).AddItemAsync(OwnerId, listId, type, workId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
        }

        [TestCase(RecommendationContentType.Article, AnnouncementId)]
        [TestCase(RecommendationContentType.Article, FeedbackId)]
        [TestCase(RecommendationContentType.Novel, DeletedNovelId)]
        [TestCase(RecommendationContentType.Novel, PrivateNovelId)]
        public async Task LikeAsync_WithUnavailableWork_ReturnsNotFound(RecommendationContentType type, int workId)
        {
            using var context = _database.CreateContext();

            var result = await new ContentListService(context).LikeAsync(OwnerId, type, workId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That(await context.ContentLikes.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task LikeAsync_WhenAlreadyLiked_KeepsSingleLike()
        {
            using (var context = _database.CreateContext())
            {
                await new ContentListService(context).LikeAsync(OwnerId, RecommendationContentType.Article, ArticleId);
            }

            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                var result = await service.LikeAsync(OwnerId, RecommendationContentType.Article, ArticleId);
                Assert.That(result.Succeeded, Is.True);
                Assert.That(await service.IsLikedAsync(OwnerId, RecommendationContentType.Article, ArticleId), Is.True);
            }

            using var check = _database.CreateContext();
            Assert.That(await check.ContentLikes.CountAsync(l => l.ProfileId == OwnerId), Is.EqualTo(1));
        }

        [Test]
        public async Task SaveChanges_WithDuplicateLike_ThrowsDbUpdateException()
        {
            using var context = _database.CreateContext();
            context.ContentLikes.Add(new ContentLike { ProfileId = OwnerId, NovelId = NovelId });
            context.ContentLikes.Add(new ContentLike { ProfileId = OwnerId, NovelId = NovelId });

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }

        [Test]
        public async Task UnlikeAsync_WhenNotLiked_Succeeds()
        {
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            await service.LikeAsync(OwnerId, RecommendationContentType.Novel, NovelId);

            var first = await service.UnlikeAsync(OwnerId, RecommendationContentType.Novel, NovelId);
            var second = await service.UnlikeAsync(OwnerId, RecommendationContentType.Novel, NovelId);

            Assert.That(first.Succeeded && second.Succeeded, Is.True);
            Assert.That(await service.IsLikedAsync(OwnerId, RecommendationContentType.Novel, NovelId), Is.False);
        }

        [Test]
        public async Task GetListPageAsync_WithDeletedAndBlockedWorks_SkipsThemAndCountsUnavailable()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId);
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Article, ArticleId);
            }

            // 加入之後作品才被刪除、封鎖
            using (var context = _database.CreateContext())
            {
                await context.Novels.Where(n => n.NovelID == NovelId).ExecuteUpdateAsync(s => s.SetProperty(n => n.Block, true));
                await context.Articles.Where(a => a.ArticleID == ArticleId).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDeleted, true));
            }

            using var check = _database.CreateContext();
            var checkService = new ContentListService(check);
            var page = await checkService.GetListPageAsync(listId, OwnerId);
            var overview = await checkService.GetOverviewAsync(OwnerId);

            Assert.That(page!.Works, Is.Empty);
            Assert.That(page.UnavailableCount, Is.EqualTo(2));
            Assert.That(overview.Lists.Single().WorkCount, Is.Zero);
        }

        [Test]
        public async Task GetLikedAsync_WithDeletedWork_SkipsItAndCountsUnavailable()
        {
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                await service.LikeAsync(OwnerId, RecommendationContentType.Novel, NovelId);
                await service.LikeAsync(OwnerId, RecommendationContentType.Article, ArticleId);
                await context.Articles.Where(a => a.ArticleID == ArticleId).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDeleted, true));
            }

            using var check = _database.CreateContext();
            var checkService = new ContentListService(check);
            var liked = await checkService.GetLikedAsync(OwnerId);
            var overview = await checkService.GetOverviewAsync(OwnerId);

            Assert.That(liked.Works.Select(w => (w.Type, w.Id)), Is.EqualTo(new[] { (RecommendationContentType.Novel, NovelId) }));
            Assert.That(liked.UnavailableCount, Is.EqualTo(1));
            Assert.That(overview.LikedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task ReorderAsync_WithPartialOrder_PutsGivenItemsFirst()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            int novelItem, articleItem;
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                novelItem = (await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId)).Id!.Value;
                articleItem = (await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Article, ArticleId)).Id!.Value;
            }

            using (var context = _database.CreateContext())
            {
                var result = await new ContentListService(context).ReorderAsync(OwnerId, listId, [articleItem, 12345]);
                Assert.That(result.Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var page = await new ContentListService(check).GetListPageAsync(listId, OwnerId);
            Assert.That(page!.Works.Select(w => w.ItemId), Is.EqualTo(new int?[] { articleItem, novelItem }));
        }

        [Test]
        public async Task RemoveWatchedAsync_RemovesOnlyWorksViewedAfterAdding()
        {
            int listId;
            int? novelItemId;
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                listId = await service.GetOrCreateWatchLaterIdAsync(OwnerId);
                novelItemId = (await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId)).Id;
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Article, ArticleId);
            }

            using (var context = _database.CreateContext())
            {
                var addedAt = await context.ContentListItems.Where(i => i.ContentListId == listId).MaxAsync(i => i.AddedTime);
                // 小說在加入之後看過；文章只在加入之前看過
                context.Set<NovelViewer>().Add(new NovelViewer { ProfileID = OwnerId, NovelID = NovelId, ViewDate = addedAt.AddMinutes(5), SeqNo = 1 });
                context.Set<ArticleViewer>().Add(new ArticleViewer { ProfileID = OwnerId, ArticleID = ArticleId, ViewDate = addedAt.AddDays(-1), SeqNo = 1 });
                await context.SaveChangesAsync();
            }

            using (var context = _database.CreateContext())
            {
                var result = await new ContentListService(context).RemoveWatchedAsync(OwnerId, listId);
                Assert.That(result.Count, Is.EqualTo(1));
                // 前端用移除的項目 ID 移除畫面上的作品並提供復原
                Assert.That(result.ItemIds, Is.EqualTo(new[] { novelItemId!.Value }));
            }

            using var check = _database.CreateContext();
            var remaining = await check.ContentListItems.Where(i => i.ContentListId == listId).ToListAsync();
            Assert.That(remaining.Select(i => i.ArticleId), Is.EqualTo(new int?[] { ArticleId }));
        }

        /// <summary>
        /// 加入清單之後作品才改成私人房間：在裡面讀的不算看過（Issue #488）
        /// </summary>
        /// <param name="isPrivate">是不是在私人房間裡讀的</param>
        /// <param name="expected">移除幾部</param>
        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public async Task RemoveWatchedAsync_WithEpisodeRead_IgnoresReadsInPrivateNovels(bool isPrivate, int expected)
        {
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            var listId = await service.GetOrCreateWatchLaterIdAsync(OwnerId);
            await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId);
            var readAt = DateTime.Now.AddMinutes(5);
            context.EpisodeReads.Add(new EpisodeRead
            {
                ProfileId = OwnerId,
                Episode = new Episode { Title = "章節", Content = "內容", NovelID = NovelId },
                IsPrivate = isPrivate,
                FirstReadAt = readAt,
                LastReadAt = readAt,
            });
            await context.SaveChangesAsync();

            var result = await service.RemoveWatchedAsync(OwnerId, listId);

            Assert.That(result.Count, Is.EqualTo(expected));
        }

        [Test]
        public async Task RemoveWatchedAsync_OnCustomList_ReturnsInvalid()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            using var context = _database.CreateContext();

            var result = await new ContentListService(context).RemoveWatchedAsync(OwnerId, listId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.Invalid));
        }

        [Test]
        public async Task DeleteAsync_ByOwner_HidesListAndKeepsItemsForRestore()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單", Visibility = ContentListVisibility.Public });
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId);
                Assert.That((await service.DeleteAsync(OwnerId, listId)).Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var checkService = new ContentListService(check);
            var page = await checkService.GetListPageAsync(listId, OwnerId);
            var publicLists = await checkService.GetPublicListsAsync(OwnerId, pageIndex: 1);
            var overview = await checkService.GetOverviewAsync(OwnerId);
            var itemCount = await check.ContentListItems.CountAsync();
            Assert.Multiple(() =>
            {
                Assert.That(page, Is.Null);
                Assert.That(publicLists, Is.Empty);
                Assert.That(overview.Lists, Is.Empty);
                Assert.That(overview.RecentlyDeleted.Select(l => (l.Id, l.WorkCount)), Is.EqualTo(new[] { (listId, 1) }));
                Assert.That(itemCount, Is.EqualTo(1));
            });
        }

        [Test]
        public async Task RestoreAsync_WithinRestorePeriod_RestoresListWithItems()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單", Visibility = ContentListVisibility.Public });
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId);
                await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Article, ArticleId);
                await service.DeleteAsync(OwnerId, listId);
            }

            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                Assert.That((await service.RestoreAsync(OwnerId, listId)).Succeeded, Is.True);
                // 連點：已經復原過也視為成功
                Assert.That((await service.RestoreAsync(OwnerId, listId)).Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var checkService = new ContentListService(check);
            var page = await checkService.GetListPageAsync(listId, null);
            var overview = await checkService.GetOverviewAsync(OwnerId);
            Assert.Multiple(() =>
            {
                Assert.That(page, Is.Not.Null);
                Assert.That(page!.Works.Select(w => w.Id), Is.EqualTo(new[] { NovelId, ArticleId }));
                Assert.That(overview.RecentlyDeleted, Is.Empty);
                Assert.That(overview.Lists.Select(l => l.Id), Is.EqualTo(new[] { listId }));
            });
        }

        [Test]
        public async Task RestoreAsync_AfterRestorePeriod_ReturnsNotFound()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            using (var context = _database.CreateContext())
            {
                await new ContentListService(context).DeleteAsync(OwnerId, listId);
                await ExpireAsync(context, listId);
            }

            using var check = _database.CreateContext();
            var service = new ContentListService(check);

            var result = await service.RestoreAsync(OwnerId, listId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That((await service.GetOverviewAsync(OwnerId)).RecentlyDeleted, Is.Empty);
        }

        [Test]
        public async Task RestoreAsync_ByOtherUser_ReturnsNotFound()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "公開", Visibility = ContentListVisibility.Public });
            using (var context = _database.CreateContext())
            {
                await new ContentListService(context).DeleteAsync(OwnerId, listId);
            }

            using var check = _database.CreateContext();

            var result = await new ContentListService(check).RestoreAsync(OtherId, listId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.NotFound));
            Assert.That(await check.ContentLists.AnyAsync(l => l.ContentListId == listId && l.IsDeleted), Is.True);
        }

        [Test]
        public async Task DeleteAsync_WithExpiredDeletedList_PurgesOnlyOwnExpiredItems()
        {
            var expiredId = await CreateListAsync(OwnerId, new ContentListInput { Title = "過期" });
            var recentId = await CreateListAsync(OwnerId, new ContentListInput { Title = "剛刪" });
            var otherUsersId = await CreateListAsync(OtherId, new ContentListInput { Title = "別人的" });
            using (var context = _database.CreateContext())
            {
                var service = new ContentListService(context);
                await service.AddItemAsync(OwnerId, expiredId, RecommendationContentType.Novel, NovelId);
                await service.AddItemAsync(OwnerId, recentId, RecommendationContentType.Novel, NovelId);
                await service.AddItemAsync(OtherId, otherUsersId, RecommendationContentType.Novel, NovelId);
                await service.DeleteAsync(OwnerId, expiredId);
                await service.DeleteAsync(OtherId, otherUsersId);
                await ExpireAsync(context, expiredId);
                await ExpireAsync(context, otherUsersId);
            }

            using (var context = _database.CreateContext())
            {
                await new ContentListService(context).DeleteAsync(OwnerId, recentId);
            }

            using var check = _database.CreateContext();
            var remaining = await check.ContentListItems.Select(i => i.ContentListId).OrderBy(id => id).ToListAsync();
            Assert.That(remaining, Is.EqualTo(new[] { recentId, otherUsersId }.OrderBy(id => id)));
        }

        [Test]
        public async Task GetPublicListsAsync_ListsOnlyPublicCustomLists()
        {
            await CreateListAsync(OwnerId, new ContentListInput { Title = "公開", Visibility = ContentListVisibility.Public });
            await CreateListAsync(OwnerId, new ContentListInput { Title = "私人" });
            using var context = _database.CreateContext();
            await new ContentListService(context).GetOrCreateWatchLaterIdAsync(OwnerId);

            var lists = await new ContentListService(context).GetPublicListsAsync(OwnerId, pageIndex: 1);

            Assert.That(lists.Select(l => l.Title), Is.EqualTo(new[] { "公開" }));
        }

        [Test]
        public async Task GetPublicListsAsync_WithMoreThanOnePage_ReturnsRequestedPage()
        {
            await AddListsAsync(ContentListService.PublicListPageSize + 1, ContentListVisibility.Public);
            using var context = _database.CreateContext();
            var service = new ContentListService(context);

            var first = await service.GetPublicListsAsync(OwnerId, pageIndex: 1);
            var last = await service.GetPublicListsAsync(OwnerId, pageIndex: 99);

            Assert.That(first, Has.Count.EqualTo(ContentListService.PublicListPageSize));
            Assert.That(last, Has.Count.EqualTo(1));
            Assert.That((last.PageIndex, last.TotalPages), Is.EqualTo((2, 2)));
            Assert.That(first.Select(l => l.Id), Does.Not.Contain(last[0].Id));
        }

        [Test]
        public async Task CreateAsync_WhenAtLimit_ReturnsLimitReached()
        {
            await AddListsAsync(Parameters.ContentListMaxPerMember - 1);
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            await service.GetOrCreateWatchLaterIdAsync(OwnerId);

            var last = await service.CreateAsync(OwnerId, new ContentListInput { Title = "最後一個" });
            var over = await service.CreateAsync(OwnerId, new ContentListInput { Title = "多的" });
            var other = await service.CreateAsync(OtherId, new ContentListInput { Title = "別人的" });

            Assert.That(last.Succeeded, Is.True, "稍後觀看不算");
            Assert.That(over.Status, Is.EqualTo(ContentListCommandStatus.LimitReached));
            Assert.That(over.Error, Does.Contain(Parameters.ContentListMaxPerMember.ToString()));
            Assert.That(other.Succeeded, Is.True);
        }

        [Test]
        public async Task CreateAsync_WithManyRecentlyDeleted_ReturnsLimitReached()
        {
            await AddListsAsync(Parameters.ContentListMaxWithDeleted, isDeleted: true);
            using var context = _database.CreateContext();
            var service = new ContentListService(context);

            var over = await service.CreateAsync(OwnerId, new ContentListInput { Title = "清單" });
            await context.ContentLists.ExecuteUpdateAsync(s => s.SetProperty(l => l.UpdateTime, DateTime.Now.AddDays(-Parameters.ContentListRestoreDays - 1)));
            var later = await service.CreateAsync(OwnerId, new ContentListInput { Title = "清單" });

            Assert.That(over.Status, Is.EqualTo(ContentListCommandStatus.LimitReached));
            Assert.That(later.Succeeded, Is.True, "超過復原期限的不算");
        }

        [Test]
        public async Task RestoreAsync_WhenAtLimit_ReturnsLimitReached()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "刪除的" });
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            await service.DeleteAsync(OwnerId, listId);
            await AddListsAsync(Parameters.ContentListMaxPerMember);

            var result = await service.RestoreAsync(OwnerId, listId);

            Assert.That(result.Status, Is.EqualTo(ContentListCommandStatus.LimitReached));
        }

        [Test]
        public async Task GetMembershipsAsync_WithoutWatchLater_ListsItFirst()
        {
            var listId = await CreateListAsync(OwnerId, new ContentListInput { Title = "清單" });
            using var context = _database.CreateContext();
            var service = new ContentListService(context);
            var itemId = (await service.AddItemAsync(OwnerId, listId, RecommendationContentType.Novel, NovelId)).Id;

            var memberships = await service.GetMembershipsAsync(OwnerId, RecommendationContentType.Novel, NovelId);

            Assert.That(memberships, Has.Count.EqualTo(2));
            Assert.That(memberships[0].Kind, Is.EqualTo(ContentListKind.WatchLater));
            Assert.That(memberships[0].ListId, Is.Null);
            Assert.That(memberships[1].ItemId, Is.EqualTo(itemId));
        }

        /// <summary>
        /// 把已刪除清單的刪除時間改到復原期限之前
        /// </summary>
        private static Task ExpireAsync(ApplicationDbContext context, int listId) =>
            context.ContentLists
                .Where(l => l.ContentListId == listId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.UpdateTime, DateTime.Now.AddDays(-Parameters.ContentListRestoreDays - 1)));

        /// <summary>
        /// 透過服務建立自訂清單，回傳清單 ID
        /// </summary>
        private async Task<int> CreateListAsync(string ownerId, ContentListInput input)
        {
            using var context = _database.CreateContext();
            var result = await new ContentListService(context).CreateAsync(ownerId, input);
            Assert.That(result.Succeeded, Is.True, result.Error);
            return result.Id!.Value;
        }

        /// <summary>
        /// 直接在資料庫建立擁有者的多個自訂清單
        /// </summary>
        private async Task AddListsAsync(int count, ContentListVisibility visibility = ContentListVisibility.Private, bool isDeleted = false)
        {
            using var context = _database.CreateContext();
            for (var i = 0; i < count; i++)
            {
                var list = NewList(OwnerId, ContentListKind.Custom);
                list.Visibility = visibility;
                list.IsDeleted = isDeleted;
                context.ContentLists.Add(list);
            }

            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 建立還沒存檔的清單（直接寫進資料庫，略過服務的檢查）
        /// </summary>
        private static ContentList NewList(string ownerId, ContentListKind kind) => new()
        {
            ProfileId = ownerId,
            Kind = kind,
            Title = kind == ContentListKind.WatchLater ? ContentListService.WatchLaterTitle : "清單",
            CreateTime = DateTime.Now,
            UpdateTime = DateTime.Now,
        };

        /// <summary>
        /// 新增會員與個人檔案
        /// </summary>
        private static void AddProfile(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }

        /// <summary>
        /// 新增作者的小說
        /// </summary>
        private static void AddNovel(ApplicationDbContext context, int id, bool isDeleted = false, bool block = false)
        {
            context.Novels.Add(new Novel
            {
                NovelID = id,
                Title = $"小說 {id}",
                Introduction = "介紹",
                ProfileID = AuthorId,
                IsDeleted = isDeleted,
                Block = block,
            });
        }

        /// <summary>
        /// 新增作者的文章
        /// </summary>
        private static void AddArticle(ApplicationDbContext context, int id, ArticleType type)
        {
            context.Articles.Add(new Article
            {
                ArticleID = id,
                Title = $"文章 {id}",
                Content = "內容",
                ProfileID = AuthorId,
                Type = type,
            });
        }
    }
}
