using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.CharacterModel;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #295：新章節與新文章的追蹤通知（<see cref="FollowUpdateNotifier"/>）
    /// </summary>
    [TestFixture]
    public class FollowUpdateNotifierTests
    {
        private const string AuthorId = "author";
        private const string NovelFollowerId = "novel-follower";
        private const string AuthorFollowerId = "author-follower";
        private const string BothFollowerId = "both-follower";
        private const string VoterId = "voter";

        /// <summary>
        /// 現在時間（UTC）；伺服器時區用 UTC，伺服器時間與 UTC 相同
        /// </summary>
        private static readonly DateTime Now = new(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { AuthorId, NovelFollowerId, AuthorFollowerId, BothFollowerId, VoterId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
            }

            context.Novels.Add(new Novel { NovelID = 1, Title = "作品", Introduction = "介紹介紹", ProfileID = AuthorId, CreateTime = new DateTime(2026, 1, 1) });
            // 第一集早就通知過了
            context.Episodes.Add(NewEpisode(1, Now.AddDays(-10), notified: true));
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task RunAsync_WhenEpisodeHasNoFollowers_StillSetsNotifiedAt()
        {
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5))));

            await using var context = _database.CreateContext();
            var result = await CreateNotifier(context).RunAsync(Now);

            Assert.That(result.Episodes, Is.EqualTo(1));
            Assert.That(result.Notifications, Is.Zero);
            var episode = await context.Episodes.AsNoTracking().SingleAsync(e => e.EpisodeID == 2);
            Assert.That(episode.NotifiedAt, Is.EqualTo(Now));
        }

        [Test]
        public async Task RunAsync_InPrivateNovel_NotifiesOnlyMembers()
        {
            await AddFollowsAsync();
            await AddAsync(context =>
            {
                context.Novels.Single().Visibility = NovelVisibility.MembersOnly;
                context.NovelMembers.Add(new NovelMember { NovelId = 1, ProfileId = BothFollowerId, JoinedAt = Now });
                context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5)));
            });

            await using (var context = _database.CreateContext())
            {
                await CreateNotifier(context).RunAsync(Now);
            }

            await using var query = _database.CreateContext();
            Assert.That(await query.Notifications.Select(n => n.ProfileID).ToListAsync(), Is.EqualTo(new[] { BothFollowerId }));
        }

        [Test]
        public async Task RunAsync_WhenRunTwice_NotifiesOnlyOnce()
        {
            await AddFollowsAsync();
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5))));

            await using (var context = _database.CreateContext())
            {
                await CreateNotifier(context).RunAsync(Now);
            }

            await using (var context = _database.CreateContext())
            {
                var second = await CreateNotifier(context).RunAsync(Now.AddMinutes(10));
                Assert.That(second.Episodes, Is.Zero);
            }

            await using var query = _database.CreateContext();
            var recipients = await query.Notifications.Select(n => n.ProfileID).ToListAsync();
            Assert.That(recipients, Is.EquivalentTo(new[] { NovelFollowerId, AuthorFollowerId, BothFollowerId }));
        }

        [Test]
        public async Task RunAsync_WhenFollowingBothNovelAndAuthor_SendsOneNotification()
        {
            await AddFollowsAsync();
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5))));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            var notifications = await context.Notifications.AsNoTracking().Where(n => n.ProfileID == BothFollowerId).ToListAsync();
            Assert.That(notifications, Has.Count.EqualTo(1));
            Assert.That(notifications[0].Type, Is.EqualTo(NotificationType.NewEpisode));
            Assert.That(notifications[0].Title, Is.EqualTo("發布了《作品》的新章節"));
            Assert.That(notifications[0].Excerpt, Is.EqualTo("第 2 集"));
            Assert.That(notifications[0].ActorID, Is.EqualTo(AuthorId));
            Assert.That(notifications[0].Url, Is.EqualTo("/Episodes/Details?id=2"));
        }

        [Test]
        public async Task RunAsync_WhenVoterAlsoFollows_SendsOnlyTheVotingNotification()
        {
            await AddFollowsAsync();
            // 投過上一集投票的人，有一位也追蹤了作品
            await AddVotingAsync(episodeId: 1, endedAt: Now.AddDays(-2), voterIds: [VoterId, NovelFollowerId]);
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5), basedOnVotingId: 1)));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            var notifications = await context.Notifications.AsNoTracking().ToListAsync();
            Assert.That(notifications.Select(n => n.ProfileID), Is.Unique);
            var voterTitle = "依你參與的投票結果，寫成了《作品》的下一集";
            Assert.That(notifications.Single(n => n.ProfileID == VoterId).Title, Is.EqualTo(voterTitle));
            Assert.That(notifications.Single(n => n.ProfileID == NovelFollowerId).Title, Is.EqualTo(voterTitle));
            Assert.That(notifications.Single(n => n.ProfileID == AuthorFollowerId).Title, Is.EqualTo("發布了《作品》的新章節"));
        }

        [Test]
        public async Task RunAsync_WhenEpisodeIsNotBasedOnVoting_SendsOnlyFollowerNotifications()
        {
            await AddFollowsAsync();
            // 上一集有已經結束的投票，但作者選了「不是依投票寫成」
            await AddVotingAsync(episodeId: 1, endedAt: Now.AddDays(-2), voterIds: [VoterId, NovelFollowerId]);
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5))));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            var notifications = await context.Notifications.AsNoTracking().ToListAsync();
            Assert.That(notifications.Select(n => n.ProfileID), Is.EquivalentTo(new[] { NovelFollowerId, AuthorFollowerId, BothFollowerId }));
            Assert.That(notifications.Select(n => n.Title), Is.All.EqualTo("發布了《作品》的新章節"));
        }

        [Test]
        public async Task RunAsync_WhenEpisodeMarkedBasedOnOlderVoting_NotifiesThatVotingsVoters()
        {
            await AddVotingAsync(episodeId: 1, endedAt: Now.AddDays(-5), voterIds: [VoterId]);
            await AddAsync(context =>
            {
                // 第二集沒有投票；第三集標記依第一集的投票寫成
                context.Episodes.Add(NewEpisode(2, Now.AddDays(-4), notified: true));
                context.Episodes.Add(NewEpisode(3, Now.AddMinutes(-5), basedOnVotingId: 1));
            });

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            var notification = await context.Notifications.AsNoTracking().SingleAsync();
            Assert.That(notification.ProfileID, Is.EqualTo(VoterId));
            Assert.That(notification.Url, Is.EqualTo("/Episodes/Details?id=3"));
        }

        [Test]
        public async Task RunAsync_WhenAuthorVotedAndFollowsOwnNovel_DoesNotNotifyAuthor()
        {
            await AddAsync(context => context.Follows.Add(new Follow { FollowerID = AuthorId, NovelID = 1, UpdateTime = Now }));
            await AddVotingAsync(episodeId: 1, endedAt: Now.AddDays(-2), voterIds: [AuthorId]);
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5), basedOnVotingId: 1)));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            Assert.That(await context.Notifications.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task RunAsync_WhenPublishedMoreThanThreeDaysAgo_MarksWithoutNotifying()
        {
            await AddFollowsAsync();
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddDays(-4))));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            Assert.That(await context.Notifications.CountAsync(), Is.Zero);
            var episode = await context.Episodes.AsNoTracking().SingleAsync(e => e.EpisodeID == 2);
            Assert.That(episode.NotifiedAt, Is.Not.Null);
        }

        [Test]
        public async Task RunAsync_WhenEpisodeScheduledInFuture_WaitsUntilPublished()
        {
            await AddFollowsAsync();
            await AddAsync(context => context.Episodes.Add(NewEpisode(2, Now.AddHours(1))));

            await using (var context = _database.CreateContext())
            {
                var result = await CreateNotifier(context).RunAsync(Now);
                Assert.That(result.Episodes, Is.Zero);
            }

            await using (var context = _database.CreateContext())
            {
                var result = await CreateNotifier(context).RunAsync(Now.AddHours(1));
                Assert.That(result.Notifications, Is.EqualTo(3));
            }
        }

        [Test]
        public async Task RunAsync_WhenAuthorPostsSeveralArticles_SendsOneMergedNotification()
        {
            await AddFollowsAsync();
            await AddAsync(context =>
            {
                context.Articles.Add(NewArticle(1, "第一篇"));
                context.Articles.Add(NewArticle(2, "第二篇"));
                context.Articles.Add(NewArticle(3, "第三篇"));
            });

            await using var context = _database.CreateContext();
            var result = await CreateNotifier(context).RunAsync(Now);

            Assert.That(result.Articles, Is.EqualTo(3));
            // 文章只通知追蹤作者的會員，只追蹤作品的人不收
            var notifications = await context.Notifications.AsNoTracking().ToListAsync();
            Assert.That(notifications.Select(n => n.ProfileID), Is.EquivalentTo(new[] { AuthorFollowerId, BothFollowerId }));
            Assert.That(notifications[0].Type, Is.EqualTo(NotificationType.NewArticle));
            Assert.That(notifications[0].Title, Is.EqualTo("發表了 3 篇新文章"));
            Assert.That(notifications[0].Excerpt, Is.EqualTo("《第一篇》、《第二篇》、《第三篇》"));
            Assert.That(await context.Articles.CountAsync(a => a.NotifiedAt == null), Is.Zero);
        }

        [Test]
        public async Task RunAsync_WhenAuthorPostsOneArticle_LinksToTheArticle()
        {
            await AddFollowsAsync();
            await AddAsync(context => context.Articles.Add(NewArticle(1, "<b>標題</b>")));

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);

            var notification = await context.Notifications.AsNoTracking().FirstAsync();
            // 標題以 HTML 顯示，作者輸入的文字要編碼
            Assert.That(notification.Title, Is.EqualTo("發表了新文章《&lt;b&gt;標題&lt;/b&gt;》"));
            Assert.That(notification.Url, Is.EqualTo("/Articles/Details?id=1"));
        }

        [Test]
        public async Task RunAsync_WithCharactersMarkedBeforePublish_NotifiesCreatorsOnce()
        {
            await AddAsync(context =>
            {
                context.Series.Add(new Series { SeriesId = 1, ProfileId = AuthorId, Title = "系列", CreateTime = Now, UpdateTime = Now });
                context.CharacterRecruitments.Add(new CharacterRecruitment { CharacterRecruitmentId = 1, NovelId = 1, Needs = "角色", CreatedAt = Now, UpdatedAt = Now });
                context.Episodes.Add(NewEpisode(2, Now.AddMinutes(-5)));
                context.CharacterSubmissions.AddRange(NewCharacter(1, VoterId, "<嚮導>"), NewCharacter(2, NovelFollowerId, "船長"), NewCharacter(3, AuthorId, "作者的角色"));
                context.EpisodeCharacters.AddRange(
                    new EpisodeCharacter { EpisodeId = 2, CharacterSubmissionId = 1, CreatedAt = Now.AddHours(-1) },
                    // 發布後才標記的，網站已經立即通知過
                    new EpisodeCharacter { EpisodeId = 2, CharacterSubmissionId = 2, CreatedAt = Now.AddMinutes(-1) },
                    new EpisodeCharacter { EpisodeId = 2, CharacterSubmissionId = 3, CreatedAt = Now.AddHours(-1) });
            });

            await using var context = _database.CreateContext();
            await CreateNotifier(context).RunAsync(Now);
            await CreateNotifier(context).RunAsync(Now.AddMinutes(10));

            var notification = await context.Notifications.AsNoTracking().SingleAsync();
            Assert.That(notification.ProfileID, Is.EqualTo(VoterId));
            Assert.That(notification.Type, Is.EqualTo(NotificationType.CharacterSubmission));
            Assert.That(notification.Title, Is.EqualTo("你原創的角色〈&lt;嚮導&gt;〉在〈第 2 集〉出場了。"));
            Assert.That(notification.Url, Is.EqualTo("/Episodes/Details?id=2"));
        }

        /// <summary>
        /// 建立募集 1 採用的投稿角色
        /// </summary>
        private static CharacterSubmission NewCharacter(int id, string profileId, string name) => new()
        {
            CharacterSubmissionId = id,
            CharacterRecruitmentId = 1,
            ProfileId = profileId,
            CharacterName = name,
            ValuesJson = "[]",
            Status = CharacterSubmissionStatus.Adopted,
            CreatedAt = Now,
        };

        /// <summary>
        /// 建立以 UTC 為伺服器時區的通知服務
        /// </summary>
        private static FollowUpdateNotifier CreateNotifier(ApplicationDbContext context) => new(context, TimeZoneInfo.Utc);

        /// <summary>
        /// 用新的 DbContext 新增測試資料並儲存
        /// </summary>
        private async Task AddAsync(Action<ApplicationDbContext> add)
        {
            await using var context = _database.CreateContext();
            add(context);
            await context.SaveChangesAsync();
        }

        /// <summary>
        /// 追蹤：一位只追蹤作品、一位只追蹤作者、一位兩者都追蹤
        /// </summary>
        private Task AddFollowsAsync() => AddAsync(context => context.Follows.AddRange(
            new Follow { FollowerID = NovelFollowerId, NovelID = 1, UpdateTime = Now },
            new Follow { FollowerID = AuthorFollowerId, ProfileID = AuthorId, UpdateTime = Now },
            new Follow { FollowerID = BothFollowerId, NovelID = 1, UpdateTime = Now },
            new Follow { FollowerID = BothFollowerId, ProfileID = AuthorId, UpdateTime = Now }));

        /// <summary>
        /// 已結束的投票（一個選項）與投票者的票
        /// </summary>
        private Task AddVotingAsync(int episodeId, DateTime endedAt, string[] voterIds) => AddAsync(context =>
        {
            var option = new NormalOption { NormalOptionID = 1, Content = "選項", VotingID = 1 };
            context.Votings.Add(new Voting
            {
                VotingID = 1,
                Title = "下一步",
                EpisodeID = episodeId,
                Policy = PolicyType.Equality,
                Limit = LimitType.Time,
                End = true,
                EndedAt = endedAt,
                NormalOptions = [option],
            });
            foreach (var voterId in voterIds)
            {
                context.Votes.Add(new Vote { OwnerID = voterId, NormalOptionID = 1, Value = 1 });
            }
        });

        [Test]
        public async Task RunAsync_WhenOneAuthorHasManyWorks_AlsoProcessesOtherAuthors()
        {
            const int count = FollowUpdateNotifier.BatchSize + 10;
            await AddAsync(context =>
            {
                context.Episodes.AddRange(Enumerable.Range(100, count).Select(id => NewEpisode(id, Now.AddMinutes(-5))));
                context.Articles.AddRange(Enumerable.Range(100, count).Select(id => NewArticle(id, "文章")));

                // 另一位作者的作品比較晚建立
                context.Novels.Add(new Novel { NovelID = 2, Title = "另一部", Introduction = "介紹介紹", ProfileID = VoterId, CreateTime = new DateTime(2026, 1, 1) });
                var episode = NewEpisode(1000, Now.AddMinutes(-1));
                episode.NovelID = 2;
                episode.OwnerID = VoterId;
                context.Episodes.Add(episode);
                var article = NewArticle(1000, "另一篇");
                article.ProfileID = VoterId;
                context.Articles.Add(article);
            });

            await using var context = _database.CreateContext();
            var first = await CreateNotifier(context).RunAsync(Now);
            var second = await CreateNotifier(context).RunAsync(Now.AddMinutes(10));

            Assert.That((first.Episodes, first.Articles), Is.EqualTo((FollowUpdateNotifier.AuthorBatchSize + 1, FollowUpdateNotifier.AuthorBatchSize + 1)));
            Assert.That((second.Episodes, second.Articles), Is.EqualTo((FollowUpdateNotifier.AuthorBatchSize, FollowUpdateNotifier.AuthorBatchSize)));
            Assert.That((await context.Episodes.AsNoTracking().SingleAsync(e => e.EpisodeID == 1000)).NotifiedAt, Is.EqualTo(Now));
            Assert.That((await context.Articles.AsNoTracking().SingleAsync(a => a.ArticleID == 1000)).NotifiedAt, Is.EqualTo(Now));
        }

        /// <summary>
        /// 建立作者在作品 1 的章節
        /// </summary>
        private static Episode NewEpisode(int id, DateTime publishAt, bool notified = false, int? basedOnVotingId = null) => new()
        {
            EpisodeID = id,
            Title = $"第 {id} 集",
            Content = "內容",
            NovelID = 1,
            OwnerID = AuthorId,
            PublishAt = publishAt,
            UpdateTime = publishAt,
            NotifiedAt = notified ? publishAt : null,
            BasedOnVotingID = basedOnVotingId,
        };

        /// <summary>
        /// 建立作者發表的一般文章，id 越大發表時間越早
        /// </summary>
        private static Article NewArticle(int id, string title) => new()
        {
            ArticleID = id,
            Title = title,
            Content = "內容",
            ProfileID = AuthorId,
            CreateTime = Now.AddMinutes(-id),
            UpdateTime = Now.AddMinutes(-id),
            Type = ArticleType.General,
        };
    }
}
