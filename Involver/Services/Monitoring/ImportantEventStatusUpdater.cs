using DataAccess.Data;
using DataAccess.Models.Monitoring;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Monitoring;

/// <summary>
/// 處理人資訊（標記已確認、已忽略時寫入事件）
/// </summary>
/// <param name="ProfileId">處理人的 ProfileID</param>
/// <param name="UserName">處理人當下的用戶名</param>
/// <param name="HandledAtUtc">處理時間（UTC）</param>
public sealed record ImportantEventHandler(string ProfileId, string UserName, DateTime HandledAtUtc);

/// <summary>
/// 變更重要事件的處理狀態（後台的單筆按鈕與多選共用）
/// </summary>
public static class ImportantEventStatusUpdater
{
    /// <summary>
    /// 多選一次最多處理的筆數（列表一頁 30 筆，留一些餘裕）
    /// </summary>
    public const int MaxBatchSize = 100;

    /// <summary>
    /// 變更單筆事件的狀態，不論目前是什麼狀態
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="id">事件 Id</param>
    /// <param name="status">新狀態</param>
    /// <param name="handler">處理人；改回未處理時不使用，可以是 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>找到並變更時為 true</returns>
    public static async Task<bool> SetStatusAsync(
        ApplicationDbContext context,
        long id,
        ImportantEventStatus status,
        ImportantEventHandler handler,
        CancellationToken cancellationToken)
    {
        var importantEvent = await context.ImportantEvents.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (importantEvent is null)
        {
            return false;
        }

        Apply(importantEvent, status, handler);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// 把多筆「未處理」的事件標記為已確認或已忽略。
    /// 已經被處理過的事件（例如別的管理員剛處理）會略過，不覆蓋原本的處理人
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="ids">事件 Id；重複的只算一次，最多 <see cref="MaxBatchSize"/> 筆</param>
    /// <param name="status">新狀態，只能是已確認或已忽略</param>
    /// <param name="handler">處理人</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>實際變更的筆數</returns>
    /// <exception cref="ArgumentException">狀態是未處理或不正確，或筆數超過上限</exception>
    public static async Task<int> HandleOpenEventsAsync(
        ApplicationDbContext context,
        IEnumerable<long> ids,
        ImportantEventStatus status,
        ImportantEventHandler handler,
        CancellationToken cancellationToken)
    {
        if (status is not (ImportantEventStatus.Acknowledged or ImportantEventStatus.Ignored))
        {
            throw new ArgumentException("多選只能標記為已確認或已忽略。", nameof(status));
        }

        var distinctIds = ids.Distinct().ToList();
        if (distinctIds.Count > MaxBatchSize)
        {
            throw new ArgumentException($"一次最多處理 {MaxBatchSize} 筆。", nameof(ids));
        }

        if (distinctIds.Count == 0)
        {
            return 0;
        }

        var events = await context.ImportantEvents
            .Where(e => distinctIds.Contains(e.Id) && e.Status == ImportantEventStatus.Open)
            .ToListAsync(cancellationToken);

        foreach (var importantEvent in events)
        {
            Apply(importantEvent, status, handler);
        }

        await context.SaveChangesAsync(cancellationToken);
        return events.Count;
    }

    /// <summary>
    /// 設定狀態與處理人；改回未處理時清除處理人
    /// </summary>
    /// <param name="importantEvent">事件</param>
    /// <param name="status">新狀態</param>
    /// <param name="handler">處理人</param>
    private static void Apply(ImportantEvent importantEvent, ImportantEventStatus status, ImportantEventHandler handler)
    {
        importantEvent.Status = status;
        if (status == ImportantEventStatus.Open)
        {
            importantEvent.HandledByProfileId = null;
            importantEvent.HandledByUserName = null;
            importantEvent.HandledAt = null;
        }
        else
        {
            importantEvent.HandledByProfileId = handler.ProfileId;
            importantEvent.HandledByUserName = handler.UserName;
            importantEvent.HandledAt = handler.HandledAtUtc;
        }
    }
}
