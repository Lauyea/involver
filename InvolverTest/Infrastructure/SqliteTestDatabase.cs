using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace InvolverTest.Infrastructure
{
    /// <summary>
    /// 測試用的 SQLite 記憶體資料庫。連線開著的期間資料都在；Dispose 後資料庫消失
    /// </summary>
    public sealed class SqliteTestDatabase : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<ApplicationDbContext> _options;

        /// <summary>
        /// 建立資料庫並依模型建立資料表
        /// </summary>
        public SqliteTestDatabase()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            // SQL Server 的函式，SQLite 沒有：nvarchar 每個字元 2 個位元組
            _connection.CreateFunction("DATALENGTH", (string? text) => text == null ? (long?)null : text.Length * 2L);

            _options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection)
                .Options;

            using var context = CreateContext();
            context.Database.EnsureCreated();
        }

        /// <summary>
        /// 建立新的 DbContext（共用同一個資料庫）
        /// </summary>
        /// <returns>DbContext</returns>
        public ApplicationDbContext CreateContext() => new TestDbContext(_options);

        /// <summary>
        /// 建立新的 DbContext，在它第一次開始交易之前執行一個動作，模擬檢查之後、鎖住資料之前，另一個請求先存檔
        /// </summary>
        /// <param name="change">用另一個 DbContext 做的修改</param>
        /// <returns>DbContext</returns>
        public ApplicationDbContext CreateContextWithChangeBeforeTransaction(Action<ApplicationDbContext> change)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>(_options)
                .AddInterceptors(new BeforeTransactionInterceptor(() =>
                {
                    using var other = CreateContext();
                    change(other);
                    other.SaveChanges();
                }))
                .Options;
            return new TestDbContext(options);
        }

        /// <summary>
        /// 建立有重試的 DbContext，和排程的連線一樣不允許在執行策略之外自己開交易。第一次提交時模擬暫時性錯誤
        /// </summary>
        /// <param name="committed">true：資料已經提交才斷線；false：提交前斷線，交易會回復</param>
        /// <returns>DbContext</returns>
        public ApplicationDbContext CreateContextWithTransientCommitFailure(bool committed)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection, sqlite => sqlite.ExecutionStrategy(dependencies => new TransientRetryStrategy(dependencies)))
                .AddInterceptors(new FailFirstCommitInterceptor(committed))
                .Options;
            return new TestDbContext(options);
        }

        /// <summary>
        /// 建立新的 DbContext，在它第一次存檔之前執行一個動作，模擬查詢之後、存檔之前，另一個請求先存檔。
        /// 只存一筆資料時 EF Core 不會開始交易，<see cref="CreateContextWithChangeBeforeTransaction"/> 不會觸發
        /// </summary>
        /// <param name="change">用另一個 DbContext 做的修改</param>
        /// <returns>DbContext</returns>
        public ApplicationDbContext CreateContextWithChangeBeforeSave(Action<ApplicationDbContext> change)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>(_options)
                .AddInterceptors(new BeforeSaveInterceptor(() =>
                {
                    using var other = CreateContext();
                    change(other);
                    other.SaveChanges();
                }))
                .Options;
            return new TestDbContext(options);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _connection.Dispose();
        }

        /// <summary>
        /// 模擬的暫時性錯誤
        /// </summary>
        private sealed class TransientException() : Exception("模擬的暫時性錯誤");

        /// <summary>
        /// 遇到模擬的暫時性錯誤時立即重試
        /// </summary>
        /// <param name="dependencies">執行策略的相依物件</param>
        private sealed class TransientRetryStrategy(ExecutionStrategyDependencies dependencies)
            : ExecutionStrategy(dependencies, maxRetryCount: 2, maxRetryDelay: TimeSpan.FromMilliseconds(1))
        {
            /// <inheritdoc />
            protected override bool ShouldRetryOn(Exception exception) => exception is TransientException;
        }

        /// <summary>
        /// 第一次提交時丟出暫時性錯誤
        /// </summary>
        /// <param name="committed">是否在提交之後才丟</param>
        private sealed class FailFirstCommitInterceptor(bool committed) : DbTransactionInterceptor
        {
            private bool _failed;

            /// <inheritdoc />
            public override ValueTask<InterceptionResult> TransactionCommittingAsync(
                DbTransaction transaction,
                TransactionEventData eventData,
                InterceptionResult result,
                CancellationToken cancellationToken = default)
            {
                FailOnce(when: !committed);
                return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
            }

            /// <inheritdoc />
            public override Task TransactionCommittedAsync(
                DbTransaction transaction,
                TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                FailOnce(when: committed);
                return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
            }

            /// <summary>
            /// 只在第一次丟出暫時性錯誤
            /// </summary>
            private void FailOnce(bool when)
            {
                if (when && !_failed)
                {
                    _failed = true;
                    throw new TransientException();
                }
            }
        }

        /// <summary>
        /// 第一次開始交易之前執行一個動作
        /// </summary>
        /// <param name="action">要執行的動作</param>
        private sealed class BeforeTransactionInterceptor(Action action) : DbTransactionInterceptor
        {
            private Action? _action = action;

            /// <inheritdoc />
            public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
                DbConnection connection,
                TransactionStartingEventData eventData,
                InterceptionResult<DbTransaction> result,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Exchange(ref _action, null)?.Invoke();
                return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
            }
        }

        /// <summary>
        /// 第一次存檔之前執行一個動作
        /// </summary>
        /// <param name="action">要執行的動作</param>
        private sealed class BeforeSaveInterceptor(Action action) : SaveChangesInterceptor
        {
            private Action? _action = action;

            /// <inheritdoc />
            public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Exchange(ref _action, null)?.Invoke();
                return base.SavingChangesAsync(eventData, result, cancellationToken);
            }
        }

        /// <summary>
        /// 調整只有 SQL Server 支援的設定，讓模型可以在 SQLite 建立
        /// </summary>
        private sealed class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                // SeqNo 在 SQL Server 由資料庫產生，測試中改由程式指定
                modelBuilder.Entity<Profile>().Property(p => p.SeqNo).ValueGeneratedNever();
                modelBuilder.Entity<ProfileAchievement>().Property(p => p.SeqNo).ValueGeneratedNever();
                modelBuilder.Entity<ProfileAchievement>().HasIndex(p => p.SeqNo).IsUnique(false);
                modelBuilder.Entity<NovelViewer>().Property(v => v.SeqNo).ValueGeneratedNever();
                modelBuilder.Entity<ArticleViewer>().Property(v => v.SeqNo).ValueGeneratedNever();
                // SQLite 沒有 AT TIME ZONE
                modelBuilder.Entity<Article>().Property(a => a.CreateTime).HasDefaultValueSql("CURRENT_TIMESTAMP");
                // SQLite 沒有 SYSUTCDATETIME()；CURRENT_TIMESTAMP 在 SQLite 是 UTC
                modelBuilder.Entity<InvolverUser>().Property(u => u.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
            }
        }
    }
}
