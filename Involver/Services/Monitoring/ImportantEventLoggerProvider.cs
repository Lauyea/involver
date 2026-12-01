using System.Diagnostics;
using System.Security.Claims;

using DataAccess.Models.Monitoring;
using DataAccess.Services;

using Microsoft.AspNetCore.Diagnostics;

namespace Involver.Services.Monitoring;

/// <summary>
/// Issue #259：把重要的 Log（見 <see cref="ImportantEventClassifier.ShouldCapture"/>）放進 <see cref="ImportantEventQueue"/>，
/// 由背景服務寫進資料庫，給管理員後台的「重要事件」頁面使用。
/// </summary>
/// <param name="queue">背景佇列</param>
/// <param name="httpContextAccessor">取得目前 request 的使用者與路徑</param>
[ProviderAlias("ImportantEvents")]
public sealed class ImportantEventLoggerProvider(ImportantEventQueue queue, IHttpContextAccessor httpContextAccessor) : ILoggerProvider
{
    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new ImportantEventLogger(categoryName, queue, httpContextAccessor);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <summary>
    /// 單一 category 的 logger
    /// </summary>
    private sealed class ImportantEventLogger(string categoryName, ImportantEventQueue queue, IHttpContextAccessor httpContextAccessor) : ILogger
    {
        /// <summary>
        /// 不支援 scope
        /// </summary>
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        /// <summary>
        /// Warning 以上，而且不在背景寫入的流程裡
        /// </summary>
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && !ImportantEventSuppression.IsSuppressed;

        /// <summary>
        /// 符合條件的 Log 放進佇列
        /// </summary>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (!IsEnabled(logLevel) || !ImportantEventClassifier.ShouldCapture(logLevel, eventId, categoryName))
            {
                return;
            }

            var (userId, requestPath) = GetRequestInfo();
            var category = ImportantEventClassifier.Classify(eventId, categoryName, exception);

            queue.Enqueue(new ImportantEventEntry
            {
                Category = category,
                Level = logLevel,
                EventId = eventId.Id,
                EventName = eventId.Name,
                Source = categoryName,
                Message = formatter(state, exception) ?? string.Empty,
                ExceptionType = exception?.GetType().FullName,
                ExceptionDetail = exception?.ToString(),
                OccurredAt = DateTime.UtcNow,
                TraceId = Activity.Current?.TraceId.ToHexString(),
                UserId = userId,
                RequestPath = requestPath,
                FingerprintDetail = ImportantEventFingerprint.GetDetail(category, requestPath, exception),
            });
        }

        /// <summary>
        /// 取得目前 request 的使用者 Id 與路徑；不在 request 中或 request 已結束時為 null
        /// </summary>
        /// <returns>使用者 Id 與路徑</returns>
        private (string UserId, string RequestPath) GetRequestInfo()
        {
            try
            {
                var httpContext = httpContextAccessor.HttpContext;
                if (httpContext is null)
                {
                    return (null, null);
                }

                return (httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier), GetOriginalPath(httpContext));
            }
            catch (ObjectDisposedException)
            {
                return (null, null);
            }
        }
    }

    /// <summary>
    /// 出錯的原始路徑。例外處理器（UseExceptionHandler）會把 Request.Path 改成錯誤頁再記錄未處理例外，
    /// 這時從 <see cref="IExceptionHandlerPathFeature"/> 取回原本的路徑
    /// </summary>
    /// <param name="httpContext">目前的 request</param>
    /// <returns>路徑</returns>
    public static string GetOriginalPath(HttpContext httpContext)
    {
        var originalPath = httpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;
        return string.IsNullOrEmpty(originalPath) ? httpContext.Request.Path.Value : originalPath;
    }
}

/// <summary>
/// 重要事件指紋的額外資訊
/// </summary>
public static class ImportantEventFingerprint
{
    /// <summary>
    /// 壞掉的站內連結依路徑分開；有例外時依丟出例外的方法分開
    /// （未處理例外都由同一個 middleware 記錄，只看 logger category 會把不同地方的錯誤合併成一筆）
    /// </summary>
    /// <param name="category">分類</param>
    /// <param name="requestPath">Request 路徑</param>
    /// <param name="exception">例外</param>
    /// <returns>額外資訊或 null</returns>
    public static string GetDetail(ImportantEventCategory category, string requestPath, Exception exception)
    {
        if (category == ImportantEventCategory.BrokenLink)
        {
            return requestPath;
        }

        if (exception is null)
        {
            return null;
        }

        try
        {
            var site = exception.GetBaseException().TargetSite;
            return site is null ? null : $"{site.DeclaringType?.FullName}.{site.Name}";
        }
        catch (Exception)
        {
            // 取不到丟出位置時只用例外類型分組
            return null;
        }
    }
}

/// <summary>
/// 暫停寫入重要事件。背景寫入資料庫時開啟，避免寫入失敗的 Log（例如 EF Core 的錯誤）又被寫入而無限迴圈
/// </summary>
public static class ImportantEventSuppression
{
    private static readonly AsyncLocal<bool> Suppressed = new();

    /// <summary>
    /// 目前的非同步流程是否暫停寫入
    /// </summary>
    public static bool IsSuppressed => Suppressed.Value;

    /// <summary>
    /// 在目前的非同步流程（與之後 await 的延續）暫停寫入
    /// </summary>
    public static void Suppress()
    {
        Suppressed.Value = true;
    }
}
