using System.Data.Common;

using DataAccess.Models.Monitoring;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Monitoring;

/// <summary>
/// 判斷一筆 Log 要不要寫進重要事件，以及屬於哪個分類
/// </summary>
public static class ImportantEventClassifier
{
    /// <summary>
    /// 背景寫入的 logger category。寫入失敗的 Log 不再寫進重要事件，避免無限迴圈
    /// </summary>
    public static readonly string WriterCategory = typeof(ImportantEventWriter).FullName;

    /// <summary>
    /// 本站程式的 logger category 前綴。EventId 範圍只對本站的 Log 有意義，套件的 EventId 可能剛好落在同一個範圍
    /// </summary>
    public const string OwnCodePrefix = "Involver";

    /// <summary>
    /// 未處理例外的 logger category
    /// </summary>
    private static readonly string[] UnhandledCategories =
    [
        "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",
        "Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddleware",
        "Microsoft.AspNetCore.Server.Kestrel",
        "Microsoft.AspNetCore.Hosting.Diagnostics",
    ];

    /// <summary>
    /// 是否寫進重要事件：Error 以上一律寫入；Warning 只寫有指定分類範圍 EventId 的業務事件
    /// </summary>
    /// <param name="level">等級</param>
    /// <param name="eventId">EventId</param>
    /// <param name="loggerCategory">logger category</param>
    /// <returns>是否寫入</returns>
    public static bool ShouldCapture(LogLevel level, EventId eventId, string loggerCategory)
    {
        if (level == LogLevel.None || string.Equals(loggerCategory, WriterCategory, StringComparison.Ordinal))
        {
            return false;
        }

        if (level >= LogLevel.Error)
        {
            return true;
        }

        return level == LogLevel.Warning && CategoryOfOwnEvent(eventId, loggerCategory) is not null;
    }

    /// <summary>
    /// 取得分類：先看 EventId 範圍，再看例外類型與 logger category
    /// </summary>
    /// <param name="eventId">EventId</param>
    /// <param name="loggerCategory">logger category</param>
    /// <param name="exception">例外</param>
    /// <returns>分類</returns>
    public static ImportantEventCategory Classify(EventId eventId, string loggerCategory, Exception exception)
    {
        if (CategoryOfOwnEvent(eventId, loggerCategory) is { } byEventId)
        {
            return byEventId;
        }

        if (loggerCategory.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) || IsDatabaseException(exception))
        {
            return ImportantEventCategory.Database;
        }

        if (UnhandledCategories.Any(c => loggerCategory.StartsWith(c, StringComparison.Ordinal)))
        {
            return ImportantEventCategory.UnhandledException;
        }

        return ImportantEventCategory.Other;
    }

    /// <summary>
    /// 本站程式的 EventId 對應的分類；不是本站的 logger category 或不在範圍內時為 null
    /// </summary>
    /// <param name="eventId">EventId</param>
    /// <param name="loggerCategory">logger category</param>
    /// <returns>分類或 null</returns>
    private static ImportantEventCategory? CategoryOfOwnEvent(EventId eventId, string loggerCategory)
    {
        return loggerCategory.StartsWith(OwnCodePrefix, StringComparison.Ordinal)
            ? ImportantEventIds.CategoryOf(eventId.Id)
            : null;
    }

    /// <summary>
    /// 例外（含內層例外）是否來自資料庫
    /// </summary>
    /// <param name="exception">例外</param>
    /// <returns>是否為資料庫例外</returns>
    private static bool IsDatabaseException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException or DbUpdateException)
            {
                return true;
            }
        }

        return false;
    }
}
