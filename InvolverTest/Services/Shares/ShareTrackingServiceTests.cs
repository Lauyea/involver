using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.ShareModel;

using Involver.Services.Shares;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

using NUnit.Framework;

namespace InvolverTest.Services.Shares
{
    /// <summary>
    /// Issue #298：記錄分享與從分享連結進來的讀者（<see cref="ShareTrackingService"/>）
    /// </summary>
    [TestFixture]
    public class ShareTrackingServiceTests
    {
        private const string AuthorId = "author";

        private static readonly DateTimeOffset Now = new(2026, 12, 8, 4, 0, 0, TimeSpan.Zero);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
            context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
            context.Novels.AddRange(
                new Novel { NovelID = 1, Title = "作品一", Introduction = "介紹介紹", ProfileID = AuthorId },
                new Novel { NovelID = 2, Title = "已刪除的作品", Introduction = "介紹介紹", ProfileID = AuthorId, IsDeleted = true });
            context.Episodes.AddRange(
                NewEpisode(1, publishAt: Now.UtcDateTime.AddDays(-1)),
                NewEpisode(2, publishAt: Now.UtcDateTime.AddDays(1)),
                NewEpisode(3, publishAt: Now.UtcDateTime.AddDays(-1)));
            context.Votings.AddRange(
                new Voting { VotingID = 1, Title = "下一步", EpisodeID = 1 },
                new Voting { VotingID = 2, Title = "別章的投票", EpisodeID = 3 });
            context.Articles.Add(new Article { ArticleID = 1, Title = "文章", Content = "內容", ProfileID = AuthorId });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task RecordShareAsync_WithVotingInEpisode_SavesShareEvent()
        {
            using (var context = _database.CreateContext())
            {
                var recorded = await CreateService(context).RecordShareAsync(
                    new ShareTarget(ShareContentType.Episode, 1, 1), ShareMethod.WebShare, isMember: true);
                Assert.That(recorded, Is.True);
            }

            using var query = _database.CreateContext();
            var share = await query.ShareEvents.SingleAsync();
            Assert.That(share.ContentType, Is.EqualTo(ShareContentType.Episode));
            Assert.That(share.ContentId, Is.EqualTo(1));
            Assert.That(share.VotingId, Is.EqualTo(1));
            Assert.That(share.Method, Is.EqualTo(ShareMethod.WebShare));
            Assert.That(share.IsMember, Is.True);
            Assert.That(share.SharedAt, Is.EqualTo(Now.UtcDateTime));
        }

        [Test]
        public async Task RecordShareAsync_WhenVotingBelongsToOtherEpisode_DoesNotSave()
        {
            using var context = _database.CreateContext();

            var recorded = await CreateService(context).RecordShareAsync(
                new ShareTarget(ShareContentType.Episode, 1, 2), ShareMethod.CopyLink, isMember: false);

            Assert.That(recorded, Is.False);
            Assert.That(await context.ShareEvents.CountAsync(), Is.Zero);
        }

        [TestCase(ShareContentType.Episode, 2, TestName = "RecordShareAsync_WhenEpisodeIsScheduled_DoesNotSave")]
        [TestCase(ShareContentType.Novel, 2, TestName = "RecordShareAsync_WhenNovelIsDeleted_DoesNotSave")]
        [TestCase(ShareContentType.Article, 99, TestName = "RecordShareAsync_WhenArticleDoesNotExist_DoesNotSave")]
        public async Task RecordShareAsync_WhenContentIsNotPublic_DoesNotSave(ShareContentType contentType, int contentId)
        {
            using var context = _database.CreateContext();

            var recorded = await CreateService(context).RecordShareAsync(
                new ShareTarget(contentType, contentId, null), ShareMethod.CopyLink, isMember: false);

            Assert.That(recorded, Is.False);
            Assert.That(await context.ShareEvents.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task RecordShareAsync_WhenNovelHasVotingId_DoesNotSave()
        {
            using var context = _database.CreateContext();

            var recorded = await CreateService(context).RecordShareAsync(
                new ShareTarget(ShareContentType.Novel, 1, 1), ShareMethod.CopyLink, isMember: false);

            Assert.That(recorded, Is.False);
        }

        [Test]
        public async Task RecordVisitAsync_WhenSameVisitorComesTwice_SavesOnce()
        {
            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                var first = await service.RecordVisitAsync(new ShareTarget(ShareContentType.Episode, 1, 1), "203.0.113.5", isMember: false);
                var second = await service.RecordVisitAsync(new ShareTarget(ShareContentType.Episode, 1, null), "203.0.113.5", isMember: false);

                Assert.That(first, Is.True);
                Assert.That(second, Is.False);
            }

            using var query = _database.CreateContext();
            var visit = await query.ShareVisits.SingleAsync();
            Assert.That(visit.VotingId, Is.EqualTo(1));
            Assert.That(visit.IsMember, Is.False);
            Assert.That(visit.VisitorHash, Has.Length.EqualTo(64));
            Assert.That(visit.VisitorHash, Does.Not.Contain("203.0.113.5"));
        }

        [Test]
        public async Task RecordVisitAsync_WhenSameVisitorOpensOtherContent_SavesBoth()
        {
            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                await service.RecordVisitAsync(new ShareTarget(ShareContentType.Episode, 1, null), "reader", isMember: true);
                await service.RecordVisitAsync(new ShareTarget(ShareContentType.Novel, 1, null), "reader", isMember: true);
                await service.RecordVisitAsync(new ShareTarget(ShareContentType.Article, 1, null), "reader", isMember: true);
            }

            using var query = _database.CreateContext();
            Assert.That(await query.ShareVisits.CountAsync(), Is.EqualTo(3));
            Assert.That(await query.ShareVisits.Select(v => v.VisitorHash).Distinct().CountAsync(), Is.EqualTo(1));
        }

        [Test]
        public async Task RecordVisitAsync_WhenContentIsScheduled_DoesNotSave()
        {
            using var context = _database.CreateContext();

            var recorded = await CreateService(context).RecordVisitAsync(
                new ShareTarget(ShareContentType.Episode, 2, null), "203.0.113.5", isMember: false);

            Assert.That(recorded, Is.False);
            Assert.That(await context.ShareVisits.CountAsync(), Is.Zero);
        }

        [Test]
        public void HashVisitor_WhenSameKeyIsMemberOrVisitor_ReturnsDifferentHashes()
        {
            var member = ShareTrackingService.HashVisitor("abc", isMember: true);
            var visitor = ShareTrackingService.HashVisitor("abc", isMember: false);

            Assert.That(member, Is.Not.EqualTo(visitor));
            Assert.That(member, Is.EqualTo(ShareTrackingService.HashVisitor("abc", isMember: true)));
            Assert.That(member, Does.Match("^[0-9a-f]{64}$"));
        }

        [TestCase("facebookexternalhit/1.1;line-poker/1.0", ExpectedResult = true, TestName = "IsLikelyBot_WithLinePreviewBot_ReturnsTrue")]
        [TestCase("Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)", ExpectedResult = true, TestName = "IsLikelyBot_WithDiscordbot_ReturnsTrue")]
        [TestCase("curl/8.4.0", ExpectedResult = true, TestName = "IsLikelyBot_WithCurl_ReturnsTrue")]
        [TestCase("", ExpectedResult = true, TestName = "IsLikelyBot_WithEmptyUserAgent_ReturnsTrue")]
        [TestCase("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Safari Line/13.20.0",
            ExpectedResult = false, TestName = "IsLikelyBot_WithLineInAppBrowser_ReturnsFalse")]
        [TestCase("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            ExpectedResult = false, TestName = "IsLikelyBot_WithDesktopChrome_ReturnsFalse")]
        [TestCase("Mozilla/5.0 (Linux; Android 10; CUBOT X30) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
            ExpectedResult = false, TestName = "IsLikelyBot_WithCubotPhone_ReturnsFalse")]
        public bool IsLikelyBot_ReturnsExpected(string userAgent) => ShareTrackingService.IsLikelyBot(userAgent);

        [Test]
        public void HashVisitor_WithSecret_DiffersFromPlainHash()
        {
            var plain = ShareTrackingService.HashVisitor("203.0.113.5", isMember: false);
            var keyed = ShareTrackingService.HashVisitor("203.0.113.5", isMember: false, secret: "test-key");

            Assert.That(keyed, Is.Not.EqualTo(plain));
            Assert.That(keyed, Is.EqualTo(ShareTrackingService.HashVisitor("203.0.113.5", isMember: false, secret: "test-key")));
            Assert.That(keyed, Does.Match("^[0-9a-f]{64}$"));
        }

        [Test]
        public async Task RecordVisitAsync_WithConfiguredSecret_StoresKeyedHash()
        {
            using (var context = _database.CreateContext())
            {
                await CreateService(context, secret: "test-key").RecordVisitAsync(
                    new ShareTarget(ShareContentType.Novel, 1, null), "203.0.113.5", isMember: false);
            }

            using var query = _database.CreateContext();
            var visit = await query.ShareVisits.SingleAsync();
            Assert.That(visit.VisitorHash, Is.EqualTo(ShareTrackingService.HashVisitor("203.0.113.5", isMember: false, secret: "test-key")));
        }

        [Test]
        public async Task RecordVisitAsync_WhenClientKeyIsUnknown_DoesNotSave()
        {
            using var context = _database.CreateContext();

            var recorded = await CreateService(context).RecordVisitAsync(
                new ShareTarget(ShareContentType.Novel, 1, null), "unknown", isMember: false);

            Assert.That(recorded, Is.False);
            Assert.That(await context.ShareVisits.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task RecordVisitAsync_WhenVotingIsNotInEpisode_SavesWithoutVoting()
        {
            using (var context = _database.CreateContext())
            {
                var recorded = await CreateService(context).RecordVisitAsync(
                    new ShareTarget(ShareContentType.Episode, 1, 2), "203.0.113.5", isMember: false);
                Assert.That(recorded, Is.True);
            }

            using var query = _database.CreateContext();
            var visit = await query.ShareVisits.SingleAsync();
            Assert.That(visit.ContentId, Is.EqualTo(1));
            Assert.That(visit.VotingId, Is.Null);
        }

        /// <summary>
        /// 建立服務：時間固定在 <see cref="Now"/>，可以指定訪客雜湊的金鑰
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="secret">訪客雜湊的金鑰；null 時不設定</param>
        /// <returns>服務</returns>
        private static ShareTrackingService CreateService(ApplicationDbContext context, string? secret = null)
        {
            var settings = new Dictionary<string, string?>();
            if (secret != null)
            {
                settings[ShareTrackingService.VisitorHashKeySetting] = secret;
            }

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            return new ShareTrackingService(context, new FixedTimeProvider(Now), configuration);
        }

        /// <summary>
        /// 建立作品一的章節
        /// </summary>
        /// <param name="id">章節 ID</param>
        /// <param name="publishAt">發布時間（UTC）</param>
        /// <returns>章節</returns>
        private static Episode NewEpisode(int id, DateTime publishAt) => new()
        {
            EpisodeID = id,
            Title = $"第 {id} 集",
            Content = "內容",
            NovelID = 1,
            OwnerID = AuthorId,
            PublishAt = publishAt,
            UpdateTime = publishAt,
        };
    }
}
