namespace Involver.Services.Monitoring;

/// <summary>
/// 爬蟲常試探的路徑（WordPress、PHP、設定檔等）。本站沒有這些路徑，
/// 這些 request 不送進 Application Insights，也不算壞掉的站內連結。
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
}
