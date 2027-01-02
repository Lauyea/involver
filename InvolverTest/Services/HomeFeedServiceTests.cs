using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Services;
using DataAccess.Services.Recommendations;

using Involver.Services;
using Involver.Services.Recommendations;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #238：熱門排行的防灌（新帳號、Banned 不計）
    /// </summary>
    [TestFixture]
    public class HomeFeedServiceTests
    {
        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            var now = DateTime.Now;
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();

            AddUser(context, "author", 1, now.AddYears(-1));
            AddUser(context, "banned", 2, now.AddYears(-1), banned: true);
            for (var i = 1; i <= 3; i++)
            {
                AddUser(context, $"old{i}", 10 + i, now.AddYears(-1));
            }

            for (var i = 1; i <= 5; i++)
            {
                AddUser(context, $"new{i}", 20 + i, now.AddDays(-1));
            }

            AddNovel(context, 1, "真的熱門", now);
            AddNovel(context, 2, "被灌票", now);
            context.SaveChanges();

            // 《真的熱門》：3 位舊帳號；《被灌票》：1 位舊帳號 + 5 個新帳號 + 1 個 Banned
            var views = new List<View>();
            views.AddRange(Enumerable.Range(1, 3).Select(i => new View { NovelId = 1, UserId = $"old{i}", CreateTime = now.AddHours(-i) }));
            views.Add(new View { NovelId = 2, UserId = "old1", CreateTime = now.AddHours(-1) });
            views.AddRange(Enumerable.Range(1, 5).Select(i => new View { NovelId = 2, UserId = $"new{i}", CreateTime = now.AddHours(-i) }));
            views.Add(new View { NovelId = 2, UserId = "banned", CreateTime = now.AddHours(-1) });
            context.Views.AddRange(views);
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetTrendingAsync_NewAndBannedAccounts_AreNotCounted()
        {
            await using var context = _database.CreateContext();
            var service = CreateService(context, new RecommendationSettings());

            var trending = await service.GetTrendingAsync();

            Assert.That(trending.Select(c => c.ContentId).Take(2), Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task GetTrendingAsync_MinAgeZero_CountsNewAccounts()
        {
            await using var context = _database.CreateContext();
            var service = CreateService(context, new RecommendationSettings { TrustMinAccountAgeDays = 0 });

            var trending = await service.GetTrendingAsync();

            Assert.That(trending.Select(c => c.ContentId).Take(2), Is.EqualTo(new[] { 2, 1 }));
        }

        [Test]
        public async Task BuildAsync_VotingOnScheduledEpisode_IsNotShown()
        {
            await using (var setup = _database.CreateContext())
            {
                setup.Episodes.Add(new Episode
                {
                    EpisodeID = 10,
                    Title = "排定中的章節",
                    Content = "內容",
                    NovelID = 1,
                    OwnerID = "author",
                    PublishAt = DateTime.UtcNow.AddDays(1),
                    UpdateTime = DateTime.Now.AddDays(1),
                });
                setup.Votings.AddRange(
                    new Voting { VotingID = 1, Title = "已發布章節的投票", EpisodeID = 1, OwnerID = "author", Limit = LimitType.Number, CreateTime = DateTime.Now },
                    new Voting { VotingID = 2, Title = "排定章節的投票", EpisodeID = 10, OwnerID = "author", Limit = LimitType.Number, CreateTime = DateTime.Now });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old1");

            Assert.That(feed.Votings.Select(v => v.VotingId), Is.EquivalentTo(new[] { 1 }), "排定中的章節還沒發布，它的投票不出現在首頁（Issue #270）");
        }

        /// <summary>
        /// 排程還沒算到、改用自選分類推薦時，不感興趣與稍後觀看的作品也不再出現
        /// </summary>
        [TestCase(null, new[] { 1, 2 })]
        [TestCase("dismissed", new[] { 2 })]
        [TestCase("watch-later", new[] { 2 })]
        public async Task BuildAsync_ByPreferredCategory_SkipsDismissedAndWatchLater(string? state, int[] expected)
        {
            await using (var setup = _database.CreateContext())
            {
                var category = new Tag { Name = "奇幻", NormalizedName = "奇幻", IsCategory = true, CategoryScope = CategoryScope.Novel | CategoryScope.Article };
                setup.Articles.AddRange(
                    new Article { ArticleID = 1, Title = "文章一", Content = "內容", ProfileID = "author", Tags = [category] },
                    new Article { ArticleID = 2, Title = "文章二", Content = "內容", ProfileID = "author", Tags = [category] });
                foreach (var novel in await setup.Novels.Include(n => n.Tags).ToListAsync())
                {
                    novel.Tags!.Add(category);
                }

                await setup.SaveChangesAsync();
                setup.ProfileCategoryPreferences.Add(new ProfileCategoryPreference { ProfileId = "old3", TagId = category.TagId });
                if (state == "dismissed")
                {
                    setup.RecommendationFeedbacks.AddRange(
                        new RecommendationFeedback { ProfileId = "old3", ContentType = RecommendationContentType.Novel, ContentId = 1 },
                        new RecommendationFeedback { ProfileId = "old3", ContentType = RecommendationContentType.Article, ContentId = 1 });
                }
                else if (state == "watch-later")
                {
                    setup.ContentLists.Add(new ContentList
                    {
                        ProfileId = "old3",
                        Title = "稍後觀看",
                        Kind = ContentListKind.WatchLater,
                        Items = [new ContentListItem { NovelId = 1 }, new ContentListItem { ArticleId = 1 }],
                    });
                }

                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old3");

            Assert.That(feed.Recommended.Where(c => c.ContentType == RecommendationContentType.Novel).Select(c => c.ContentId), Is.EquivalentTo(expected));
            Assert.That(feed.Recommended.Where(c => c.ContentType == RecommendationContentType.Article).Select(c => c.ContentId), Is.EquivalentTo(expected));
        }

        [Test]
        public async Task BuildAsync_WhenReaderViewedPrequel_ShowsNewSequelInContinueReading()
        {
            await AddSequelAsync();

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old1");

            var card = feed.ContinueReading.Single(c => c.ContentId == 3);
            Assert.That(card.Badge, Is.EqualTo("新續作"));
            Assert.That(card.Reason, Is.EqualTo("接續你讀過的《真的熱門》"));
        }

        [Test]
        public async Task BuildAsync_WhenReaderAlreadyViewedSequel_DoesNotShowIt()
        {
            await AddSequelAsync();
            await using (var setup = _database.CreateContext())
            {
                setup.Set<NovelViewer>().Add(new NovelViewer { SeqNo = 2, ProfileID = "old1", NovelID = 3, ViewDate = DateTime.Now });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old1");

            Assert.That(feed.ContinueReading.Any(c => c.ContentId == 3), Is.False);
        }

        [Test]
        public async Task LoadNovelCardsAsync_WithSequel_SetsPositionBadge()
        {
            await AddSequelAsync();

            await using var context = _database.CreateContext();
            var cards = await CreateService(context, new RecommendationSettings()).LoadNovelCardsAsync([1, 2, 3], ContentViewer.Anonymous);

            Assert.That(cards[1].Badge, Is.EqualTo("第 1 部"));
            Assert.That(cards[3].Badge, Is.EqualTo("第 2 部"));
            Assert.That(cards[2].Badge, Is.Null);
        }

        [Test]
        public async Task BuildAsync_WithUnreadEpisodes_LinksToEarliestUnread()
        {
            var now = DateTime.Now;
            await using (var setup = _database.CreateContext())
            {
                for (var id = 11; id <= 13; id++)
                {
                    setup.Episodes.Add(new Episode { EpisodeID = id, Title = $"第 {id} 章", Content = "內容", NovelID = 1, OwnerID = "author", UpdateTime = now.AddHours(id - 20) });
                }

                setup.Follows.Add(new Follow { FollowerID = "old1", NovelID = 1, UpdateTime = now.AddHours(-20) });
                setup.EpisodeReads.Add(new EpisodeRead { ProfileId = "old1", EpisodeId = 11, FirstReadAt = now.AddHours(-9), LastReadAt = now.AddHours(-9) });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old1");

            var card = feed.ContinueReading.Single();
            Assert.That(feed.HasFollowedNovels, Is.True);
            Assert.That((card.ContentId, card.Title, card.Badge, card.EpisodeId, card.EpisodeTitle), Is.EqualTo((1, "真的熱門", "2 集未讀", (int?)12, "第 12 章")));
            Assert.That(card.UpdatedAt, Is.EqualTo(now.AddHours(-7)));
        }

        // 繼續閱讀列出自己加入的私人房間；離開的人就算還有追蹤也看不到，而且不會佔掉其他作品的位置（Issue #488）
        [TestCase("old1", new[] { 1, 2 })]
        [TestCase("old2", new[] { 2 })]
        public async Task BuildAsync_WithFollowedPrivateNovel_ShowsItOnlyToMembers(string profileId, int[] expected)
        {
            var now = DateTime.Now;
            await using (var setup = _database.CreateContext())
            {
                setup.Novels.Find(1)!.Visibility = NovelVisibility.MembersOnly;
                setup.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = "old1" });
                foreach (var novelId in new[] { 1, 2 })
                {
                    setup.Episodes.Add(new Episode { EpisodeID = 10 + novelId, Title = "新章節", Content = "內容", NovelID = novelId, OwnerID = "author", UpdateTime = now.AddHours(-novelId) });
                    setup.Follows.Add(new Follow { FollowerID = profileId, NovelID = novelId, UpdateTime = now.AddHours(-20) });
                }

                // 推薦是之前算好的，作品後來才改成私人：成員也不會在「為你推薦」看到
                setup.UserRecommendations.Add(new UserRecommendation { ProfileId = profileId, ContentType = RecommendationContentType.Novel, ContentId = 1, Rank = 0, Reason = "理由" });
                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync(profileId);

            Assert.That(feed.ContinueReading.Select(c => c.ContentId), Is.EqualTo(expected));
            Assert.That(feed.ContinueReading.Where(c => c.IsPrivate).Select(c => c.ContentId), Is.EqualTo(expected.Where(id => id == 1)));
            Assert.That(feed.ContinueReading.Where(c => c.Section != null).Select(c => c.ContentId), Is.EqualTo(new[] { 2 }), "私人房間的卡片不記曝光與點擊");
            Assert.That(feed.Recommended.Concat(feed.Trending).Concat(feed.Newest).Select(c => c.ContentId), Does.Not.Contain(1));
        }

        [Test]
        public async Task BuildAsync_WithRecommendations_ExcludesSeenAndUnreadableInRankOrder()
        {
            var now = DateTime.Now;
            await using (var setup = _database.CreateContext())
            {
                for (var id = 11; id <= 19; id++)
                {
                    AddNovel(setup, id, $"小說 {id}", now);
                    setup.Articles.Add(new Article { ArticleID = id, Title = $"文章 {id}", Content = "內容", ProfileID = "author", Type = ArticleType.General });
                }

                await setup.SaveChangesAsync();

                // 小說：11 看過、12 追蹤中、13 稍後觀看、14 不感興趣、15 之後被封鎖、16 自己的；文章同樣的 ID 不受影響
                setup.Set<NovelViewer>().Add(new NovelViewer { SeqNo = 1, ProfileID = "old1", NovelID = 11, ViewDate = now });
                setup.Follows.Add(new Follow { FollowerID = "old1", NovelID = 12, UpdateTime = now });
                setup.ContentLists.Add(new ContentList
                {
                    ProfileId = "old1",
                    Title = "稍後觀看",
                    Kind = ContentListKind.WatchLater,
                    Items = [new ContentListItem { NovelId = 13 }, new ContentListItem { ArticleId = 17 }],
                });
                setup.RecommendationFeedbacks.Add(new RecommendationFeedback { ProfileId = "old1", ContentType = RecommendationContentType.Novel, ContentId = 14 });
                (await setup.Novels.FindAsync(15))!.Block = true;
                (await setup.Novels.FindAsync(16))!.ProfileID = "old1";

                // 文章：17 稍後觀看、18 看過
                setup.Set<ArticleViewer>().Add(new ArticleViewer { SeqNo = 1, ProfileID = "old1", ArticleID = 18, ViewDate = now });

                var rank = 0;
                foreach (var id in Enumerable.Range(11, 9).Reverse())
                {
                    setup.UserRecommendations.Add(new UserRecommendation { ProfileId = "old1", ContentType = RecommendationContentType.Article, ContentId = id, Rank = rank++, Reason = $"文章理由 {id}", SettingVersion = 3 });
                    setup.UserRecommendations.Add(new UserRecommendation { ProfileId = "old1", ContentType = RecommendationContentType.Novel, ContentId = id, Rank = rank++, Reason = $"小說理由 {id}" });
                }

                await setup.SaveChangesAsync();
            }

            await using var context = _database.CreateContext();
            var feed = await CreateService(context, new RecommendationSettings()).BuildAsync("old1");

            Assert.That(
                feed.Recommended.Select(c => $"{c.ContentType}{c.ContentId}"),
                Is.EqualTo(new[] { "Article19", "Novel19", "Novel18", "Novel17", "Article16", "Article15", "Article14", "Article13", "Article12", "Article11" }));
            Assert.That(feed.Recommended[0].Reason, Is.EqualTo("文章理由 19"));
            Assert.That(feed.Recommended[0].SettingVersion, Is.EqualTo(3));
            Assert.That(feed.Recommended.Select(c => c.Position), Is.EqualTo(Enumerable.Range(0, 10)));
        }

        /// <summary>
        /// 《真的熱門》（1）的續作（3），剛發表；old1 看過前作
        /// </summary>
        private async Task AddSequelAsync()
        {
            await using var context = _database.CreateContext();
            AddNovel(context, 3, "續作", DateTime.Now);
            await context.SaveChangesAsync();
            var sequel = await context.Novels.FindAsync(3);
            sequel!.PrequelNovelId = 1;
            sequel.CreateTime = DateTime.Now.AddDays(-1);
            context.Set<NovelViewer>().Add(new NovelViewer { SeqNo = 1, ProfileID = "old1", NovelID = 1, ViewDate = DateTime.Now.AddDays(-2) });
            await context.SaveChangesAsync();
        }

        private static HomeFeedService CreateService(ApplicationDbContext context, RecommendationSettings settings)
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            return new(context, cache, new FixedSettingsService(settings), new CategoryService(context, cache));
        }

        private static void AddUser(ApplicationDbContext context, string id, int seqNo, DateTime enrolled, bool banned = false)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile
            {
                ProfileID = id,
                UserName = id,
                SeqNo = seqNo,
                EnrollmentDate = enrolled,
                LastTimeLogin = enrolled,
                Banned = banned,
            });
        }

        private static void AddNovel(ApplicationDbContext context, int id, string title, DateTime now)
        {
            context.Novels.Add(new Novel
            {
                NovelID = id,
                Title = title,
                Introduction = "介紹介紹介紹",
                ProfileID = "author",
                CreateTime = now.AddDays(-30),
                UpdateTime = now.AddDays(-1),
            });
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                Title = "第一章",
                Content = "內容",
                NovelID = id,
                OwnerID = "author",
                UpdateTime = now.AddDays(-1),
            });
        }

        /// <summary>
        /// 固定回傳指定設定的設定服務
        /// </summary>
        private sealed class FixedSettingsService(RecommendationSettings settings) : IRecommendationSettingsService
        {
            public Task<ActiveRecommendationSettings> GetActiveAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult(new ActiveRecommendationSettings(settings, null));

            public Task<List<RecommendationSettingVersion>> GetVersionsAsync(CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<int> SaveAsync(RecommendationSettings settings, string note, string actorId, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<bool> ActivateAsync(int version, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<int?> RollbackAsync(CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
        }
    }
}
