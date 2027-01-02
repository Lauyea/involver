using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 成就指標的計算
    /// </summary>
    [TestFixture]
    public class AchievementMetricCalculatorTests
    {
        private const string UserId = "user";
        private const string OtherId = "other";

        /// <summary>
        /// 預設的現在時間：2026/6/1 08:00（台灣時間）
        /// </summary>
        private static readonly DateTimeOffset DefaultNow = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            var seqNo = 1;
            foreach (var id in new[] { UserId, OtherId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        /// <summary>
        /// 用指定的現在時間與伺服器時區計算使用者的指標
        /// </summary>
        private async Task<long> GetValueAsync(AchievementMetric metric, DateTimeOffset? utcNow = null, TimeZoneInfo? serverTimeZone = null, IUserTimeZoneResolver? userTimeZone = null)
        {
            using var context = _database.CreateContext();
            var calculator = new AchievementMetricCalculator(context, new FixedTimeProvider(utcNow ?? DefaultNow, serverTimeZone), userTimeZone);
            return await calculator.GetValueAsync(UserId, metric);
        }

        /// <summary>
        /// 新增一部作品
        /// </summary>
        private Novel AddNovel(ApplicationDbContext context, bool end = false, string ownerId = OtherId)
        {
            var novel = new Novel { Title = "測試作品", Introduction = "測試作品的介紹內容", ProfileID = ownerId, End = end };
            context.Novels.Add(novel);
            context.SaveChanges();
            return novel;
        }

        /// <summary>
        /// 新增一個章節，作者與作品相同
        /// </summary>
        /// <param name="isScheduled">作者是否排定了發布時間；未指定時，有 <paramref name="publishAtUtc"/> 就視為排定</param>
        private static Episode AddEpisode(ApplicationDbContext context, Novel novel, DateTime? publishAtUtc = null, bool isDeleted = false, bool? isScheduled = null)
        {
            var episode = new Episode
            {
                Title = "章節",
                Content = "<p>內容</p>",
                NovelID = novel.NovelID,
                OwnerID = novel.ProfileID,
                PublishAt = publishAtUtc,
                IsScheduled = isScheduled ?? publishAtUtc != null,
                IsDeleted = isDeleted,
                UpdateTime = new DateTime(2026, 1, 1, 12, 0, 0),
            };
            context.Episodes.Add(episode);
            context.SaveChanges();
            return episode;
        }

        /// <summary>
        /// 在一部作品新增一場投票，並替使用者投一票
        /// </summary>
        private void AddVote(ApplicationDbContext context, string authorId, decimal value)
        {
            var episode = AddEpisode(context, AddNovel(context, ownerId: authorId));
            context.Votes.Add(new Vote
            {
                OwnerID = UserId,
                Value = value,
                NormalOption = new NormalOption
                {
                    Content = "選項",
                    Voting = new Voting { Title = "投票", EpisodeID = episode.EpisodeID, OwnerID = authorId },
                },
            });
            context.SaveChanges();
        }

        [Test]
        public async Task GetValueAsync_VoteMetrics_IgnoreVotesOnOwnWorks()
        {
            using (var context = _database.CreateContext())
            {
                AddVote(context, OtherId, 0);
                AddVote(context, OtherId, 30);
                AddVote(context, UserId, 0);
                AddVote(context, UserId, 50);
                // 已經沒有選項的舊票照算
                context.Votes.Add(new Vote { OwnerID = UserId, Value = 5 });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.VotesCast), Is.EqualTo(3));
            Assert.That(await GetValueAsync(AchievementMetric.CoinsSpentOnVotes), Is.EqualTo(35));
        }

        [Test]
        public async Task GetValueAsync_ArticlesRead_CountsArticlesReadLongAgo()
        {
            using (var context = _database.CreateContext())
            {
                var types = new[] { ArticleType.General, ArticleType.General, ArticleType.Announcement };
                for (var i = 0; i < types.Length; i++)
                {
                    context.Articles.Add(new Article { ArticleID = i + 1, Title = "文章", Content = "內容", ProfileID = OtherId, Type = types[i] });
                    context.Set<ArticleViewer>().Add(new ArticleViewer
                    {
                        SeqNo = i + 1,
                        ProfileID = UserId,
                        ArticleID = i + 1,
                        ViewDate = DefaultNow.DateTime.AddDays(-400 * i),
                    });
                }

                // 別人看過的不算
                context.Set<ArticleViewer>().Add(new ArticleViewer { SeqNo = 4, ProfileID = OtherId, ArticleID = 1, ViewDate = DefaultNow.DateTime });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.ArticlesRead), Is.EqualTo(2));
        }

        /// <summary>
        /// 新增使用者的章節閱讀紀錄
        /// </summary>
        private static void AddRead(ApplicationDbContext context, Episode episode, DateTime? reachedEndAt, bool reachedEnd = true, string readerId = UserId, bool isPrivate = false)
        {
            var readAt = reachedEndAt ?? new DateTime(2026, 1, 1, 12, 0, 0);
            context.EpisodeReads.Add(new EpisodeRead
            {
                ProfileId = readerId,
                EpisodeId = episode.EpisodeID,
                IsPrivate = isPrivate,
                FirstReadAt = readAt,
                LastReadAt = readAt,
                ReachedEnd = reachedEnd,
                ReachedEndAt = reachedEnd ? reachedEndAt : null,
            });
            context.SaveChanges();
        }

        /// <summary>
        /// 私人房間裡的活動不計入（Issue #396）。改成公開後的數值大於 0，確認前面的 0 不是因為沒有資料
        /// </summary>
        /// <param name="metric">指標</param>
        [TestCase(AchievementMetric.VotesCast)]
        [TestCase(AchievementMetric.CoinsSpentOnVotes)]
        [TestCase(AchievementMetric.CommentsPosted)]
        [TestCase(AchievementMetric.AgreesGiven)]
        [TestCase(AchievementMetric.AgreesReceived)]
        [TestCase(AchievementMetric.MaxAgreesOnComment)]
        [TestCase(AchievementMetric.FirstCommentOnEpisode)]
        [TestCase(AchievementMetric.NovelsFollowed)]
        [TestCase(AchievementMetric.DiceRolled)]
        [TestCase(AchievementMetric.DiceCritical)]
        [TestCase(AchievementMetric.DiceFumble)]
        [TestCase(AchievementMetric.NovelsPublished)]
        [TestCase(AchievementMetric.EpisodesPublished)]
        [TestCase(AchievementMetric.WordsPublished)]
        [TestCase(AchievementMetric.NovelsCompleted)]
        [TestCase(AchievementMetric.EpisodesScheduled)]
        [TestCase(AchievementMetric.TagsUsed)]
        [TestCase(AchievementMetric.VotingsHosted)]
        [TestCase(AchievementMetric.WeeklyPublishStreak)]
        [TestCase(AchievementMetric.CreatorsSponsored)]
        [TestCase(AchievementMetric.MonthlySponsor)]
        [TestCase(AchievementMetric.SponsorshipsReceived)]
        [TestCase(AchievementMetric.NovelCoinsReceived)]
        public async Task GetValueAsync_ForActivityInPrivateNovels_CountsOnlyAfterTheyBecomePublic(AchievementMetric metric)
        {
            await SeedActivityInPrivateNovelsAsync();

            var inPrivate = await GetValueAsync(metric);
            using (var context = _database.CreateContext())
            {
                await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, NovelVisibility.Public));
            }

            var inPublic = await GetValueAsync(metric);

            Assert.That(inPrivate, Is.Zero);
            Assert.That(inPublic, Is.GreaterThan(0));
        }

        /// <summary>
        /// 建立兩部私人房間，使用者和另一位會員在裡面做了各種活動：使用者自己的一部，以及對方的一部
        /// </summary>
        private async Task SeedActivityInPrivateNovelsAsync()
        {
            using var context = _database.CreateContext();
            var own = AddNovel(context, end: true, ownerId: UserId);
            var others = AddNovel(context);
            own.Tags = [new Tag { Name = "標籤", NormalizedName = "標籤" }];
            var ownEpisode = AddEpisode(context, own, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var othersEpisode = AddEpisode(context, others);
            context.Votings.Add(new Voting { Title = "自己的投票", OwnerID = UserId, EpisodeID = ownEpisode.EpisodeID });
            var option = new NormalOption { Content = "選項", OwnerID = OtherId };
            context.Votings.Add(new Voting { Title = "對方的投票", OwnerID = OtherId, EpisodeID = othersEpisode.EpisodeID, NormalOptions = [option] });
            context.Votes.Add(new Vote { OwnerID = UserId, Value = 5, NormalOption = option });

            var comment = new Comment
            {
                Content = "評論",
                ProfileID = UserId,
                EpisodeID = othersEpisode.EpisodeID,
                DiceRolledCount = 2,
                Dices = [new Dice { Sides = 20, Value = 20 }, new Dice { Sides = 20, Value = 1 }],
            };
            var reply = new Message { Content = "回覆", ProfileID = OtherId, Comment = comment };
            context.Messages.Add(reply);
            context.Agrees.Add(new Agree { ProfileID = OtherId, Comment = comment });
            context.Agrees.Add(new Agree { ProfileID = UserId, Message = reply });
            context.Follows.Add(new Follow { FollowerID = UserId, NovelID = others.NovelID, NovelMonthlyInvolver = true });
            context.Involvings.Add(new Involving { InvolverID = UserId, NovelID = others.NovelID, Value = 5, MonthlyValue = 5, TotalValue = 5 });
            context.Involvings.Add(new Involving { InvolverID = OtherId, NovelID = own.NovelID, Value = 5, MonthlyValue = 5, TotalValue = 5 });
            await context.SaveChangesAsync();
            await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, NovelVisibility.MembersOnly));
        }

        /// <summary>
        /// 在私人房間裡的閱讀不計入（Issue #488），作品改成公開以後也一樣；公開後重新讀過才計入
        /// </summary>
        /// <param name="metric">指標</param>
        [TestCase(AchievementMetric.NovelsOpened)]
        [TestCase(AchievementMetric.EpisodesReadToEnd)]
        [TestCase(AchievementMetric.CompletedNovelsRead)]
        [TestCase(AchievementMetric.CategoriesRead)]
        [TestCase(AchievementMetric.EpisodeReadSoonAfterPublish)]
        [TestCase(AchievementMetric.EpisodeReadLateNight)]
        [TestCase(AchievementMetric.UniqueReaders)]
        public async Task GetValueAsync_ForReadsInPrivateNovels_CountsOnlyReadsAfterTheyBecomePublic(AchievementMetric metric)
        {
            // 台灣時間凌晨，章節剛發布
            var readAt = new DateTime(2026, 1, 1, 2, 5, 0);
            int othersEpisodeId, ownEpisodeId;
            using (var context = _database.CreateContext())
            {
                var others = AddNovel(context, end: true);
                others.Visibility = NovelVisibility.MembersOnly;
                others.Tags = [new Tag { Name = "奇幻", NormalizedName = "奇幻", IsCategory = true, CategoryScope = CategoryScope.Novel }];
                var own = AddNovel(context, ownerId: UserId);
                own.Visibility = NovelVisibility.MembersOnly;
                var othersEpisode = AddEpisode(context, others);
                othersEpisode.UpdateTime = readAt.AddMinutes(-5);
                var ownEpisode = AddEpisode(context, own);
                AddRead(context, othersEpisode, readAt, isPrivate: true);
                AddRead(context, ownEpisode, readAt, readerId: OtherId, isPrivate: true);
                (othersEpisodeId, ownEpisodeId) = (othersEpisode.EpisodeID, ownEpisode.EpisodeID);
            }

            var inPrivate = await GetValueAsync(metric);
            using (var context = _database.CreateContext())
            {
                await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, NovelVisibility.Public));
            }

            var afterOpened = await GetValueAsync(metric);
            using (var context = _database.CreateContext())
            {
                AddRead(context, context.Episodes.Single(e => e.EpisodeID == othersEpisodeId), readAt);
                AddRead(context, context.Episodes.Single(e => e.EpisodeID == ownEpisodeId), readAt, readerId: OtherId);
            }

            var afterRereading = await GetValueAsync(metric);

            Assert.That(inPrivate, Is.Zero);
            Assert.That(afterOpened, Is.Zero, "公開以前的閱讀不算");
            Assert.That(afterRereading, Is.EqualTo(1));
        }

        [Test]
        public void GetLunarNewYearEves_ForKnownYears_ReturnsDayBeforeLunarNewYear()
        {
            var eves = AchievementMetricCalculator.GetLunarNewYearEves(2024, 2026).ToArray();

            Assert.That(eves, Is.EqualTo(new[]
            {
                new DateOnly(2024, 2, 9),
                new DateOnly(2025, 1, 28),
                new DateOnly(2026, 2, 16),
            }));
        }

        [Test]
        public void GetLongestWeeklyStreak_WithGap_ReturnsLongestConsecutiveWeeks()
        {
            var times = new[]
            {
                new DateTime(2026, 1, 5, 10, 0, 0),  // 週一
                new DateTime(2026, 1, 11, 23, 0, 0), // 同一週的週日
                new DateTime(2026, 1, 12, 9, 0, 0),
                new DateTime(2026, 1, 19, 9, 0, 0),
                new DateTime(2026, 2, 9, 9, 0, 0),   // 中斷兩週
                new DateTime(2026, 2, 16, 9, 0, 0),
            };

            Assert.That(AchievementMetricCalculator.GetLongestWeeklyStreak(times), Is.EqualTo(3));
        }

        [Test]
        public void GetLongestWeeklyStreak_WhenEmpty_ReturnsZero()
        {
            Assert.That(AchievementMetricCalculator.GetLongestWeeklyStreak([]), Is.Zero);
        }

        [TestCase(null, 0)]
        [TestCase("", 0)]
        [TestCase("<p>你好 world&amp;</p>", 8)]
        [TestCase("<p>第一段</p>\n<p>&nbsp;第二段</p>", 6)]
        public void CountCharacters_WithHtml_CountsVisibleCharacters(string? html, long expected)
        {
            Assert.That(AchievementMetricCalculator.CountCharacters(html), Is.EqualTo(expected));
        }

        [Test]
        public async Task GetValueAsync_AgreesReceived_ExcludesOwnAgrees()
        {
            using (var context = _database.CreateContext())
            {
                var episode = AddEpisode(context, AddNovel(context));
                var comment = new Comment { Content = "留言", ProfileID = UserId, EpisodeID = episode.EpisodeID };
                context.Comments.Add(comment);
                context.SaveChanges();
                context.Agrees.Add(new Agree { CommentID = comment.CommentID, ProfileID = OtherId });
                context.Agrees.Add(new Agree { CommentID = comment.CommentID, ProfileID = UserId });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.AgreesReceived), Is.EqualTo(1));
            Assert.That(await GetValueAsync(AchievementMetric.MaxAgreesOnComment), Is.EqualTo(1));
        }

        [Test]
        public async Task GetValueAsync_DiceRolled_SumsDiceRolledCountOfOwnComments()
        {
            using (var context = _database.CreateContext())
            {
                var episode = AddEpisode(context, AddNovel(context));
                context.Comments.AddRange(
                    // 指令骰 5 顆，沒有骰子資料列
                    new Comment { Content = "指令骰", ProfileID = UserId, EpisodeID = episode.EpisodeID, DiceRolledCount = 5 },
                    // 介面擲骰 2 顆
                    new Comment
                    {
                        Content = "介面擲骰",
                        ProfileID = UserId,
                        EpisodeID = episode.EpisodeID,
                        DiceRolledCount = 2,
                        Dices = [new Dice { Sides = 6, Value = 3 }, new Dice { Sides = 6, Value = 4 }]
                    },
                    new Comment { Content = "沒擲骰", ProfileID = UserId, EpisodeID = episode.EpisodeID },
                    new Comment { Content = "別人的骰", ProfileID = OtherId, EpisodeID = episode.EpisodeID, DiceRolledCount = 9 });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.DiceRolled), Is.EqualTo(7));
        }

        [Test]
        public async Task GetValueAsync_AgreesGiven_ExcludesOwnCommentsAndMessages()
        {
            using (var context = _database.CreateContext())
            {
                var episode = AddEpisode(context, AddNovel(context));
                var ownComment = new Comment { Content = "自己的留言", ProfileID = UserId, EpisodeID = episode.EpisodeID };
                var otherComment = new Comment { Content = "別人的留言", ProfileID = OtherId, EpisodeID = episode.EpisodeID };
                context.Comments.AddRange(ownComment, otherComment);
                context.SaveChanges();
                var ownMessage = new Message { Content = "自己的回覆", ProfileID = UserId, CommentID = otherComment.CommentID };
                var otherMessage = new Message { Content = "別人的回覆", ProfileID = OtherId, CommentID = ownComment.CommentID };
                context.Messages.AddRange(ownMessage, otherMessage);
                context.SaveChanges();
                context.Agrees.AddRange(
                    new Agree { CommentID = ownComment.CommentID, ProfileID = UserId },
                    new Agree { CommentID = otherComment.CommentID, ProfileID = UserId },
                    new Agree { MessageID = ownMessage.MessageID, ProfileID = UserId },
                    new Agree { MessageID = otherMessage.MessageID, ProfileID = UserId },
                    new Agree { CommentID = otherComment.CommentID, ProfileID = OtherId });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.AgreesGiven), Is.EqualTo(2));
        }

        [Test]
        public async Task GetValueAsync_CoinsSpent_ReturnsUsedCoins()
        {
            using (var context = _database.CreateContext())
            {
                var profile = context.Profiles.Single(p => p.ProfileID == UserId);
                profile.UsedCoins = 77777.9m;
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.CoinsSpent), Is.EqualTo(77777));
        }

        [TestCase(2023, 6, 1, 3)]
        [TestCase(2023, 6, 2, 2)]
        public async Task GetValueAsync_MembershipYears_CountsFullYears(int year, int month, int day, long expected)
        {
            using (var context = _database.CreateContext())
            {
                var profile = context.Profiles.Single(p => p.ProfileID == UserId);
                profile.EnrollmentDate = new DateTime(year, month, day);
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.MembershipYears), Is.EqualTo(expected));
        }

        [TestCase(16, 0, 1)]
        [TestCase(15, 59, 0)]
        public async Task GetValueAsync_AprilFools_UsesTaiwanDate(int utcHour, int utcMinute, long expected)
        {
            var utcNow = new DateTimeOffset(2026, 3, 31, utcHour, utcMinute, 0, TimeSpan.Zero);

            Assert.That(await GetValueAsync(AchievementMetric.AprilFools, utcNow), Is.EqualTo(expected));
        }

        [Test]
        public async Task GetValueAsync_EpisodeReadLateNight_CountsTaiwanLateNightHours()
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context);
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 2, 0, 0));
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 4, 59, 0));
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 5, 0, 0));
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 1, 59, 0));
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 3, 0, 0), reachedEnd: false);
            }

            Assert.That(await GetValueAsync(AchievementMetric.EpisodeReadLateNight), Is.EqualTo(2));
        }

        [Test]
        public async Task GetValueAsync_EpisodeReadLateNight_WithUserTimeZone_UsesUserClock()
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context);
                // 伺服器在 UTC：08:00 是紐約（-5）03:00、台灣 16:00
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 8, 0, 0));
                // 伺服器在 UTC：19:00 是紐約 14:00、台灣 03:00
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 19, 0, 0));
            }

            var newYork = Substitute.For<IUserTimeZoneResolver>();
            newYork.GetUtcOffset(UserId, Arg.Any<DateTimeOffset>()).Returns(TimeSpan.FromHours(-5));

            Assert.That(await GetValueAsync(AchievementMetric.EpisodeReadLateNight, serverTimeZone: TimeZoneInfo.Utc, userTimeZone: newYork), Is.EqualTo(1));
        }

        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public async Task GetValueAsync_EpisodePublishedLateNight_UsesAuthorClockOrTaiwanTime(bool authorInNewYork, long expected)
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context, ownerId: UserId);
                // UTC 08:00、08:30 是紐約（-5）03:00、03:30，台灣 16:00、16:30
                AddEpisode(context, novel, new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc));
                AddEpisode(context, novel, new DateTime(2026, 1, 1, 8, 30, 0, DateTimeKind.Utc));
                // UTC 19:00 是紐約 14:00、台灣 03:00
                AddEpisode(context, novel, new DateTime(2026, 1, 1, 19, 0, 0, DateTimeKind.Utc));
            }

            IUserTimeZoneResolver? userTimeZone = null;
            if (authorInNewYork)
            {
                userTimeZone = Substitute.For<IUserTimeZoneResolver>();
                userTimeZone.GetUtcOffset(UserId, Arg.Any<DateTimeOffset>()).Returns(TimeSpan.FromHours(-5));
            }

            Assert.That(await GetValueAsync(AchievementMetric.EpisodePublishedLateNight, userTimeZone: userTimeZone), Is.EqualTo(expected));
        }

        [Test]
        public async Task GetValueAsync_EpisodeReadLateNight_WhenServerUsesUtc_ConvertsToTaiwanTime()
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context);
                // 伺服器在 UTC：19:00 是台灣時間 03:00
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 19, 0, 0));
                // 伺服器在 UTC：03:00 是台灣時間 11:00
                AddRead(context, AddEpisode(context, novel), new DateTime(2026, 1, 1, 3, 0, 0));
            }

            Assert.That(await GetValueAsync(AchievementMetric.EpisodeReadLateNight, serverTimeZone: TimeZoneInfo.Utc), Is.EqualTo(1));
        }

        [Test]
        public async Task GetValueAsync_FirstCommentOnEpisode_CountsOnlyEpisodesCommentedFirst()
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context);
                var commentedLate = AddEpisode(context, novel);
                var commentedFirst = AddEpisode(context, novel);

                context.Comments.Add(new Comment { Content = "搶先", ProfileID = OtherId, EpisodeID = commentedLate.EpisodeID });
                context.SaveChanges();
                context.Comments.Add(new Comment { Content = "第二", ProfileID = UserId, EpisodeID = commentedLate.EpisodeID });
                context.SaveChanges();
                context.Comments.Add(new Comment { Content = "第一", ProfileID = UserId, EpisodeID = commentedFirst.EpisodeID });
                context.SaveChanges();
                context.Comments.Add(new Comment { Content = "又一則", ProfileID = UserId, EpisodeID = commentedFirst.EpisodeID });
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.FirstCommentOnEpisode), Is.EqualTo(1));
        }

        [Test]
        public async Task GetValueAsync_EpisodesPublished_ExcludesScheduledAndDeleted()
        {
            using (var context = _database.CreateContext())
            {
                var novel = AddNovel(context, ownerId: UserId);
                AddEpisode(context, novel);
                AddEpisode(context, novel, publishAtUtc: DefaultNow.UtcDateTime.AddMinutes(-1));
                AddEpisode(context, novel, publishAtUtc: DefaultNow.UtcDateTime.AddMinutes(1));
                AddEpisode(context, novel, isDeleted: true);
                // 立即發布的章節也會寫入 PublishAt（Issue #294），但不算排程發布
                AddEpisode(context, novel, publishAtUtc: DefaultNow.UtcDateTime.AddMinutes(-2), isScheduled: false);
            }

            Assert.That(await GetValueAsync(AchievementMetric.EpisodesPublished), Is.EqualTo(3));
            Assert.That(await GetValueAsync(AchievementMetric.EpisodesScheduled), Is.EqualTo(2));
        }

        [Test]
        public async Task GetValueAsync_CompletedNovelsRead_RequiresEveryPublishedEpisodeRead()
        {
            using (var context = _database.CreateContext())
            {
                // 讀完全部已發布章節；尚未發布的排程章節不影響
                var finished = AddNovel(context, end: true);
                AddRead(context, AddEpisode(context, finished), new DateTime(2026, 1, 1, 12, 0, 0));
                AddRead(context, AddEpisode(context, finished), new DateTime(2026, 1, 2, 12, 0, 0));
                AddEpisode(context, finished, publishAtUtc: DefaultNow.UtcDateTime.AddDays(1));

                // 還有一章沒讀到結尾
                var unfinished = AddNovel(context, end: true);
                AddRead(context, AddEpisode(context, unfinished), new DateTime(2026, 1, 1, 12, 0, 0));
                AddRead(context, AddEpisode(context, unfinished), null, reachedEnd: false);

                // 讀完但作品還沒完結
                var ongoing = AddNovel(context);
                AddRead(context, AddEpisode(context, ongoing), new DateTime(2026, 1, 1, 12, 0, 0));
            }

            Assert.That(await GetValueAsync(AchievementMetric.CompletedNovelsRead), Is.EqualTo(1));
            Assert.That(await GetValueAsync(AchievementMetric.NovelsOpened), Is.EqualTo(3));
            Assert.That(await GetValueAsync(AchievementMetric.EpisodesReadToEnd), Is.EqualTo(4));
        }

        [Test]
        public async Task GetValueAsync_CategoriesRead_CountsDistinctCategoriesOfReadNovels()
        {
            using (var context = _database.CreateContext())
            {
                var fantasy = new Tag { Name = "分類甲", NormalizedName = "分類甲", IsCategory = true };
                var history = new Tag { Name = "分類乙", NormalizedName = "分類乙", IsCategory = true };
                var unread = new Tag { Name = "分類丙", NormalizedName = "分類丙", IsCategory = true };
                var freeTag = new Tag { Name = "一般標籤", NormalizedName = "一般標籤" };

                var first = AddNovel(context);
                first.Tags = [fantasy, history, freeTag];
                var second = AddNovel(context);
                second.Tags = [fantasy];
                var notRead = AddNovel(context);
                notRead.Tags = [unread];
                context.SaveChanges();

                AddRead(context, AddEpisode(context, first), null, reachedEnd: false);
                AddRead(context, AddEpisode(context, second), new DateTime(2026, 1, 1, 12, 0, 0));
                AddEpisode(context, notRead);
            }

            Assert.That(await GetValueAsync(AchievementMetric.CategoriesRead), Is.EqualTo(2));
        }

        [Test]
        public async Task GetValueAsync_StarterSet_CountsOwnedStarterAchievementsExceptItself()
        {
            using (var context = _database.CreateContext())
            {
                var starter = new Achievement { Code = "A", Title = "甲", Content = "甲", Category = AchievementCategory.Starter, Metric = AchievementMetric.BetaLogin };
                var set = new Achievement { Code = "B", Title = "乙", Content = "乙", Category = AchievementCategory.Starter, Metric = AchievementMetric.StarterSet };
                var other = new Achievement { Code = "C", Title = "丙", Content = "丙", Category = AchievementCategory.Reader, Metric = AchievementMetric.BetaLogin };
                context.Achievements.AddRange(starter, set, other);
                context.SaveChanges();

                var seqNo = 1;
                foreach (var achievement in new[] { starter, set, other })
                {
                    context.Set<ProfileAchievement>().Add(new ProfileAchievement { ProfileID = UserId, AchievementID = achievement.AchievementID, SeqNo = seqNo++ });
                }
                context.SaveChanges();
            }

            Assert.That(await GetValueAsync(AchievementMetric.StarterSet), Is.EqualTo(1));
        }

        /// <summary>
        /// 新增某人對作品的贊助與投票累計
        /// </summary>
        private static void AddInvolving(ApplicationDbContext context, Novel novel, string involverId, decimal totalValue)
        {
            context.Involvings.Add(new Involving
            {
                InvolverID = involverId,
                NovelID = novel.NovelID,
                Value = totalValue,
                TotalValue = totalValue,
                LastTime = new DateTime(2026, 1, 1, 12, 0, 0),
            });
            context.SaveChanges();
        }

        [Test]
        public async Task GetValueAsync_NovelCoinsReceived_ReturnsMaxNovelExcludingAuthorAndDeletedNovels()
        {
            using (var context = _database.CreateContext())
            {
                var selfSponsored = AddNovel(context, ownerId: UserId);
                AddInvolving(context, selfSponsored, OtherId, 300);
                AddInvolving(context, selfSponsored, UserId, 1000);

                var popular = AddNovel(context, ownerId: UserId);
                AddInvolving(context, popular, OtherId, 500);

                var deleted = AddNovel(context, ownerId: UserId);
                deleted.IsDeleted = true;
                context.SaveChanges();
                AddInvolving(context, deleted, OtherId, 9000);

                var othersNovel = AddNovel(context, ownerId: OtherId);
                AddInvolving(context, othersNovel, UserId, 8000);
            }

            Assert.That(await GetValueAsync(AchievementMetric.NovelCoinsReceived), Is.EqualTo(500));
        }

        [Test]
        public async Task GetValueAsync_NovelCoinsReceived_WithoutNovels_ReturnsZero()
        {
            Assert.That(await GetValueAsync(AchievementMetric.NovelCoinsReceived), Is.EqualTo(0));
        }

        [Test]
        public async Task GetValueAsync_ShortNovelCoinsReceived_CountsOnlyNovelsWithFewPublishedEpisodes()
        {
            using (var context = _database.CreateContext())
            {
                // 未發布的排程章節與刪除的章節不算篇幅
                var shortNovel = AddNovel(context, ownerId: UserId);
                for (var i = 0; i < AchievementMetricCalculator.ShortNovelMaxEpisodes; i++)
                {
                    AddEpisode(context, shortNovel);
                }
                AddEpisode(context, shortNovel, publishAtUtc: DefaultNow.UtcDateTime.AddDays(1));
                AddEpisode(context, shortNovel, isDeleted: true);
                AddInvolving(context, shortNovel, OtherId, 400);

                var longNovel = AddNovel(context, ownerId: UserId);
                for (var i = 0; i <= AchievementMetricCalculator.ShortNovelMaxEpisodes; i++)
                {
                    AddEpisode(context, longNovel);
                }
                AddInvolving(context, longNovel, OtherId, 900);

                // 還沒有發布任何章節的作品不算
                var emptyNovel = AddNovel(context, ownerId: UserId);
                AddInvolving(context, emptyNovel, OtherId, 800);
            }

            Assert.That(await GetValueAsync(AchievementMetric.ShortNovelCoinsReceived), Is.EqualTo(400));
        }
    }
}
