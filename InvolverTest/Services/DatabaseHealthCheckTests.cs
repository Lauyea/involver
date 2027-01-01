using System;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Services.Monitoring;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 健康檢查端點的資料庫檢查：結果會暫存，匿名請求再多也不會一直連資料庫
    /// </summary>
    [TestFixture]
    public class DatabaseHealthCheckTests
    {
        private static readonly DateTimeOffset Start = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private SqliteTestDatabase _database = null!;
        private TimeProvider _timeProvider = null!;
        private int _contextCount;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _timeProvider = Substitute.For<TimeProvider>();
            _timeProvider.GetUtcNow().Returns(Start);
            _contextCount = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task CheckHealthAsync_WhenDatabaseIsReachable_ReturnsHealthy()
        {
            using var provider = CreateProvider(_database.CreateContext);

            Assert.That(await CheckAsync(provider), Is.EqualTo(HealthStatus.Healthy));
        }

        [Test]
        public async Task CheckHealthAsync_WhenDatabaseIsUnreachable_ReturnsUnhealthy()
        {
            using var provider = CreateProvider(CreateUnreachableContext);

            Assert.That(await CheckAsync(provider), Is.EqualTo(HealthStatus.Unhealthy));
        }

        [Test]
        public async Task CheckHealthAsync_WithinCacheDuration_ConnectsOnlyOnce()
        {
            using var provider = CreateProvider(_database.CreateContext);

            await Task.WhenAll(CheckAsync(provider), CheckAsync(provider), CheckAsync(provider));
            _timeProvider.GetUtcNow().Returns(Start + DatabaseHealthCheck.CacheDuration - TimeSpan.FromSeconds(1));
            await CheckAsync(provider);

            Assert.That(_contextCount, Is.EqualTo(1));
        }

        // 連不上的結果也會暫存，過期後要重新檢查，不能一直停在失敗
        [Test]
        public async Task CheckHealthAsync_AfterCacheExpires_ChecksAgain()
        {
            using var provider = CreateProvider(() => _contextCount == 1 ? CreateUnreachableContext() : _database.CreateContext());

            var first = await CheckAsync(provider);
            _timeProvider.GetUtcNow().Returns(Start + DatabaseHealthCheck.CacheDuration);
            var second = await CheckAsync(provider);

            Assert.That((first, second), Is.EqualTo((HealthStatus.Unhealthy, HealthStatus.Healthy)));
        }

        /// <summary>
        /// 建立只有健康檢查需要的服務，並計算建立了幾個 DbContext
        /// </summary>
        /// <param name="createContext">建立 DbContext</param>
        /// <returns>服務</returns>
        private ServiceProvider CreateProvider(Func<ApplicationDbContext> createContext)
        {
            var services = new ServiceCollection();
            services.AddSingleton(_timeProvider);
            services.AddSingleton<DatabaseHealthCheck>();
            services.AddScoped(_ =>
            {
                Interlocked.Increment(ref _contextCount);
                return createContext();
            });
            return services.BuildServiceProvider();
        }

        /// <summary>
        /// 建立連到不存在的檔案的 DbContext
        /// </summary>
        /// <returns>DbContext</returns>
        private static ApplicationDbContext CreateUnreachableContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite("DataSource=/not-exist/involver.db;Mode=ReadOnly")
                .Options);

        /// <summary>
        /// 執行一次健康檢查
        /// </summary>
        /// <param name="provider">服務</param>
        /// <returns>狀態</returns>
        private static async Task<HealthStatus> CheckAsync(IServiceProvider provider)
        {
            var check = provider.GetRequiredService<DatabaseHealthCheck>();
            var context = new HealthCheckContext
            {
                Registration = new HealthCheckRegistration("database", check, HealthStatus.Unhealthy, null),
            };
            return (await check.CheckHealthAsync(context, CancellationToken.None)).Status;
        }
    }
}
