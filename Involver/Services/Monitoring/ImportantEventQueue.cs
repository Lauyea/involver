using System.Threading.Channels;

using DataAccess.Services;

namespace Involver.Services.Monitoring;

/// <summary>
/// 重要事件的背景佇列。Logger 只把事件放進佇列，由 <see cref="ImportantEventWriter"/> 寫入資料庫，不拖慢 request。
/// 佇列滿了（資料庫寫不進去或事件暴增）就丟掉新的事件；完整的 Log 仍在 Application Insights。
/// </summary>
public sealed class ImportantEventQueue
{
    /// <summary>
    /// 佇列容量
    /// </summary>
    public const int Capacity = 1000;

    private readonly Channel<ImportantEventEntry> _channel = Channel.CreateBounded<ImportantEventEntry>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });

    /// <summary>
    /// 讀取端
    /// </summary>
    public ChannelReader<ImportantEventEntry> Reader => _channel.Reader;

    /// <summary>
    /// 放入一筆事件；佇列滿了就丟掉
    /// </summary>
    /// <param name="entry">事件</param>
    public void Enqueue(ImportantEventEntry entry)
    {
        _channel.Writer.TryWrite(entry);
    }
}
