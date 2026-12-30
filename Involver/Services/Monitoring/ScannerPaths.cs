namespace Involver.Services.Monitoring;

/// <summary>
/// 爬蟲常試探的路徑（WordPress、PHP、設定檔等）與秘密設定、金鑰檔的試探。本站沒有這些路徑，
/// 這些 request 不算壞掉的站內連結，限流時也不記；秘密設定的試探仍送進 Application Insights（見 <see cref="IsScannerOrSecretProbePath"/>）。
/// </summary>
public static class ScannerPaths
{
    private static readonly string[] Prefixes =
    [
        "/wp-",
        "/wp/",
        "/wordpress",
        "/xmlrpc",
        "/.env",
        "/.git",
        "/.aws",
        "/.ssh",
        "/.vscode",
        "/cgi-bin",
        "/phpmyadmin",
        "/pma",
        "/vendor/",
        "/owa/",
        "/autodiscover/",
        "/boaform",
        "/actuator",
        "/solr",
        "/console",
    ];

    private static readonly string[] Extensions =
    [
        ".php",
        ".asp",
        ".aspx",
        ".jsp",
        ".cgi",
        ".env",
        ".bak",
        ".sql",
        ".ini",
        ".yml",
        ".yaml",
    ];

    /// <summary>
    /// 秘密設定掃描器常試探的目錄或檔名（任何一段完全相同就算），例如 /Env、/assets/env、/config/env/production.js，
    /// 以及本站沒有的 ASP.NET 診斷頁、API 文件、GraphQL、前端框架設定檔與 App 連結設定。之後網站真的用到其中的檔名（例如 PWA 的 manifest.json、sw.js）時，要從這裡移除
    /// </summary>
    private static readonly string[] Segments =
    [
        "env",
        "_env",
        "phpinfo",
        "credentials",
        "config.js",
        "config.json",
        "aws.json",
        "api_key.json",
        "secrets.json",
        "elmah.axd",
        "trace.axd",
        "swagger.json",
        "openapi.json",
        "openid-configuration",
        "app-config.json",
        "runtime-config.js",
        "runtime-config.json",
        "firebase-config.json",
        "asset-manifest.json",
        "manifest.json",
        "ngsw.json",
        "llms.txt",
        "env-config.js",
        "settings.json",
        "package.json",
        "build-manifest.json",
        "mix-manifest.json",
        "webpack-manifest.json",
        "service-worker.js",
        "sw.js",
        "graphql",
        "api-docs",
        "apple-app-site-association",
    ];

    /// <summary>
    /// 秘密設定掃描器常試探的檔名開頭（任何一段以此開頭就算），例如 env.backup、env.txt、appsettings.Production.json、
    /// web.config.txt（IIS 的 web.config 常存有連線字串，掃描器會連同備份、改副檔名的版本一起試）
    /// </summary>
    private static readonly string[] SegmentPrefixes =
    [
        "env.",
        "appsettings",
        "web.config",
    ];

    /// <summary>
    /// 以點開頭、但是正常的路徑段。<c>/.well-known/</c> 是憑證與 App 連結驗證用的，不是爬蟲試探
    /// </summary>
    private const string WellKnownSegment = ".well-known";

    /// <summary>
    /// 是否為爬蟲試探的路徑
    /// </summary>
    /// <param name="path">Request 路徑</param>
    /// <returns>是否為爬蟲試探的路徑</returns>
    public static bool IsScannerPath(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (Prefixes.Any(p => value.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return Extensions.Any(e => value.EndsWith(e, StringComparison.OrdinalIgnoreCase))
            || value.Contains(".php/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 是否為爬蟲試探的路徑，或是秘密設定掃描器的目標（/Env、appsettings.json、.aws/credentials 等），用來決定要不要記重要事件
    /// </summary>
    /// <remarks>
    /// 秘密設定的試探不放進 <see cref="IsScannerPath"/>：那是 Application Insights 的過濾條件，
    /// 這些 request 要留在 App Insights，萬一哪天有一個回 200（設定檔外洩）才查得到。
    /// </remarks>
    /// <param name="path">Request 路徑</param>
    /// <returns>是否不必記成重要事件</returns>
    public static bool IsScannerOrSecretProbePath(PathString path)
    {
        return IsScannerPath(path)
            || (!string.IsNullOrEmpty(path.Value)
                && path.Value.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(IsSecretProbeSegment));
    }

    /// <summary>
    /// 路徑中的一段是否為秘密設定掃描器的目標：隱藏檔（.s3cfg、.aws、.mcp.json，<c>.well-known</c> 除外）、
    /// env 目錄或檔案、appsettings、常見的金鑰設定檔，以及本站沒有的診斷頁與框架設定檔
    /// </summary>
    /// <param name="segment">路徑中的一段</param>
    /// <returns>是否為掃描器的目標</returns>
    private static bool IsSecretProbeSegment(string segment)
    {
        if (segment.StartsWith('.'))
        {
            return !string.Equals(segment, WellKnownSegment, StringComparison.OrdinalIgnoreCase);
        }

        return Segments.Contains(segment, StringComparer.OrdinalIgnoreCase)
            || SegmentPrefixes.Any(p => segment.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}
