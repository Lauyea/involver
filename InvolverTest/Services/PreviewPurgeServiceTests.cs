using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// <see cref="PreviewPurgeService"/> 的測試：只刪除失效超過保留天數的試閱
    /// </summary>
    [TestFixture]
    public class PreviewPurgeServiceTests
    {
        private static readonly DateTime Cutoff = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        [Test]
        public async Task PurgeAsync_WithMixedPreviews_DeletesOnlyThoseInvalidBeforeCutoff()
        {
            using (var context = _database.CreateContext())
            {
                AddPreview(context, "expired", expiresAt: Cutoff.AddSeconds(-1));
                AddPreview(context, "revoked", expiresAt: Cutoff.AddDays(30), revokedAt: Cutoff.AddSeconds(-1));
                AddPreview(context, "at-cutoff", expiresAt: Cutoff);
                AddPreview(context, "recently-expired", expiresAt: Cutoff.AddDays(1));
                AddPreview(context, "recently-revoked", expiresAt: Cutoff.AddDays(30), revokedAt: Cutoff.AddDays(1));
                AddPreview(context, "active", expiresAt: Cutoff.AddDays(30));
                await context.SaveChangesAsync();
            }

            int deleted;
            using (var context = _database.CreateContext())
            {
                deleted = await new PreviewPurgeService(context).PurgeAsync(Cutoff);
            }

            using var verify = _database.CreateContext();
            Assert.That(deleted, Is.EqualTo(2));
            Assert.That(
                await verify.Previews.Select(p => p.Token).ToListAsync(),
                Is.EquivalentTo(new[] { "at-cutoff", "recently-expired", "recently-revoked", "active" }));
        }

        [Test]
        public async Task PurgeAsync_WithMoreThanOneBatch_DeletesAll()
        {
            const int count = (PreviewPurgeService.BatchSize * 2) + 1;
            using (var context = _database.CreateContext())
            {
                for (var i = 0; i < count; i++)
                {
                    AddPreview(context, $"expired-{i}", expiresAt: Cutoff.AddDays(-1));
                }

                AddPreview(context, "active", expiresAt: Cutoff.AddDays(30));
                await context.SaveChangesAsync();
            }

            using var purgeContext = _database.CreateContext();
            var deleted = await new PreviewPurgeService(purgeContext).PurgeAsync(Cutoff);

            Assert.That(deleted, Is.EqualTo(count));
            Assert.That(await purgeContext.Previews.Select(p => p.Token).SingleAsync(), Is.EqualTo("active"));
        }

        [Test]
        public async Task PurgeAsync_WhenNothingExpired_DeletesNothing()
        {
            using var context = _database.CreateContext();

            Assert.That(await new PreviewPurgeService(context).PurgeAsync(Cutoff), Is.Zero);
        }

        /// <summary>
        /// 加入一筆試閱
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="token">權杖，用來辨認是哪一筆</param>
        /// <param name="expiresAt">有效期限（UTC）</param>
        /// <param name="revokedAt">撤銷時間（UTC）；沒有撤銷時為 null</param>
        private static void AddPreview(ApplicationDbContext context, string token, DateTime expiresAt, DateTime? revokedAt = null)
        {
            context.Previews.Add(new Preview
            {
                Token = token,
                Title = "試閱",
                ContentHtml = "<p>內容</p>",
                PasswordHash = "hash",
                RevokePasswordHash = "hash",
                CreatedAt = Cutoff.AddDays(-60),
                ExpiresAt = expiresAt,
                RevokedAt = revokedAt,
            });
        }
    }
}
