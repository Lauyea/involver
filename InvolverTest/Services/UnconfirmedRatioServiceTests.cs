using System;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Services;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #259：近期新帳號的未驗證比例
    /// </summary>
    [TestFixture]
    public class UnconfirmedRatioServiceTests
    {
        private static readonly DateTime To = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime From = To.AddDays(-7);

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
        public async Task CheckAsync_MoreThanHalfUnconfirmed_IsHigh()
        {
            await SeedAsync(confirmed: 2, unconfirmed: 3);

            using var context = _database.CreateContext();
            var result = await new UnconfirmedRatioService(context).CheckAsync(From, To);

            Assert.Multiple(() =>
            {
                Assert.That(result.TotalCount, Is.EqualTo(5));
                Assert.That(result.UnconfirmedCount, Is.EqualTo(3));
                Assert.That(result.IsHigh, Is.True);
            });
        }

        [Test]
        public async Task CheckAsync_ExactlyHalfUnconfirmed_IsNotHigh()
        {
            await SeedAsync(confirmed: 3, unconfirmed: 3);

            using var context = _database.CreateContext();
            var result = await new UnconfirmedRatioService(context).CheckAsync(From, To);

            Assert.That(result.IsHigh, Is.False);
        }

        [Test]
        public async Task CheckAsync_TooFewUsers_IsNotHigh()
        {
            await SeedAsync(confirmed: 0, unconfirmed: 4);

            using var context = _database.CreateContext();
            var result = await new UnconfirmedRatioService(context).CheckAsync(From, To);

            Assert.Multiple(() =>
            {
                Assert.That(result.UnconfirmedCount, Is.EqualTo(4));
                Assert.That(result.IsHigh, Is.False);
            });
        }

        [Test]
        public async Task CheckAsync_UsersOutsideWindow_AreNotCounted()
        {
            using (var context = _database.CreateContext())
            {
                for (var i = 0; i < 6; i++)
                {
                    context.Users.Add(new InvolverUser { Id = $"old-{i}", UserName = $"old-{i}", CreatedAt = From.AddDays(-1) });
                    context.Users.Add(new InvolverUser { Id = $"new-{i}", UserName = $"new-{i}", CreatedAt = To.AddMinutes(10) });
                }

                await context.SaveChangesAsync();
            }

            using var verify = _database.CreateContext();
            var result = await new UnconfirmedRatioService(verify).CheckAsync(From, To);

            Assert.That(result.TotalCount, Is.Zero);
        }

        /// <summary>
        /// 在檢查期間內建立已驗證與未驗證的帳號
        /// </summary>
        /// <param name="confirmed">已驗證的帳號數</param>
        /// <param name="unconfirmed">未驗證的帳號數</param>
        private async Task SeedAsync(int confirmed, int unconfirmed)
        {
            using var context = _database.CreateContext();
            for (var i = 0; i < confirmed; i++)
            {
                context.Users.Add(new InvolverUser { Id = $"c-{i}", UserName = $"c-{i}", EmailConfirmed = true, CreatedAt = From.AddDays(1) });
            }

            for (var i = 0; i < unconfirmed; i++)
            {
                context.Users.Add(new InvolverUser { Id = $"u-{i}", UserName = $"u-{i}", EmailConfirmed = false, CreatedAt = From.AddDays(2) });
            }

            await context.SaveChangesAsync();
        }
    }
}
