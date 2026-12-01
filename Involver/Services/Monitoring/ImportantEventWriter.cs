using DataAccess.Data;
using DataAccess.Services;

namespace Involver.Services.Monitoring;

/// <summary>
/// 從 <see cref="ImportantEventQueue"/> 讀出事件，分批寫進資料庫。
/// 寫入失敗只寫 Warning（不會再寫進重要事件），丟掉這一批後繼續處理。
/// </summary>
/// <param name="queue">背景佇列</param>
/// <param name="scopeFactory">建立 DbContext 的 scope</param>
/// <param name="logger">記錄器</param>
public sealed class ImportantEventWriter(
    ImportantEventQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<ImportantEventWriter> logger) : BackgroundService
{
    /// <summary>
    /// 每批最多寫入的事件數
    /// </summary>
    public const int BatchSize = 100;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 這個流程裡產生的 Log（包含 EF Core 的）都不再寫進重要事件
        ImportantEventSuppression.Suppress();

        var batch = new List<ImportantEventEntry>(BatchSize);
        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                while (batch.Count < BatchSize && queue.Reader.TryRead(out var entry))
                {
                    batch.Add(entry);
                }

                await WriteBatchAsync(batch, stoppingToken);
                batch.Clear();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 網站關閉
        }
    }

    /// <summary>
    /// 寫入一批事件；失敗時寫 Warning 並丟掉這一批
    /// </summary>
    /// <param name="batch">事件</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task WriteBatchAsync(List<ImportantEventEntry> batch, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await new ImportantEventRecorder(context).RecordAsync(batch, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not write {Count} important events to the database.", batch.Count);
        }
    }
}
