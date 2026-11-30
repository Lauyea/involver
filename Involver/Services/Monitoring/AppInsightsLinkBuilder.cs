using System.IO.Compression;
using System.Text;

namespace Involver.Services.Monitoring;

/// <summary>
/// 產生在 Azure Portal 開啟 Application Insights 查詢的連結。
/// 需要設定 <c>Monitoring:AppInsightsResourceId</c>（Application Insights 資源的 Resource ID）；沒有設定時不產生連結。
/// </summary>
public static class AppInsightsLinkBuilder
{
    /// <summary>
    /// Application Insights Resource ID 的設定鍵
    /// </summary>
    public const string ResourceIdSetting = "Monitoring:AppInsightsResourceId";

    /// <summary>
    /// 產生查詢同一個 TraceId（operation_Id）所有紀錄的連結
    /// </summary>
    /// <param name="resourceId">Application Insights 的 Resource ID，例如 <c>/subscriptions/.../components/involver</c></param>
    /// <param name="traceId">TraceId</param>
    /// <param name="occurredAtUtc">發生時間（UTC），查詢前後各一小時</param>
    /// <returns>連結；缺少 Resource ID 或 TraceId 時為 null</returns>
    public static string BuildTraceLink(string resourceId, string traceId, DateTime occurredAtUtc)
    {
        if (string.IsNullOrWhiteSpace(resourceId) || string.IsNullOrWhiteSpace(traceId) || !IsHex(traceId))
        {
            return null;
        }

        var from = occurredAtUtc.AddHours(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var to = occurredAtUtc.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var query = $"""
            union requests, dependencies, traces, exceptions
            | where timestamp between (datetime({from}) .. datetime({to}))
            | where operation_Id == "{traceId}"
            | order by timestamp asc
            """;

        return "https://portal.azure.com/#blade/Microsoft_Azure_Monitoring_Logs/LogsBlade/resourceId/"
            + Uri.EscapeDataString(resourceId.Trim())
            + "/source/LogsBlade.AnalyticsShareLinkToQuery/q/"
            + Uri.EscapeDataString(CompressQuery(query));
    }

    /// <summary>
    /// Portal 的查詢連結格式：gzip 壓縮後 Base64
    /// </summary>
    /// <param name="query">KQL</param>
    /// <returns>壓縮後的字串</returns>
    public static string CompressQuery(string query)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(query);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return Convert.ToBase64String(output.ToArray());
    }

    /// <summary>
    /// 是否只有十六進位字元（TraceId 會直接放進 KQL 字串）
    /// </summary>
    /// <param name="value">字串</param>
    /// <returns>是否只有十六進位字元</returns>
    private static bool IsHex(string value) => value.All(Uri.IsHexDigit);
}
