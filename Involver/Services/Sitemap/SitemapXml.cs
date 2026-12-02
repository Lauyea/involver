using System.Globalization;
using System.Text;
using System.Xml;

namespace Involver.Services.Sitemap;

/// <summary>
/// 依 sitemaps.org 0.9 協定產生 sitemap 與 sitemap index 的 XML
/// </summary>
public static class SitemapXml
{
    /// <summary>
    /// 協定規定單一 sitemap 最多 50,000 個網址，超過要拆成多個並用 sitemap index 列出
    /// </summary>
    public const int MaxUrlsPerSitemap = 50_000;

    /// <summary>
    /// sitemap 的 XML namespace
    /// </summary>
    public const string Namespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    /// <summary>
    /// 產生 /sitemap.xml 的內容：網址不超過上限時直接是 sitemap，超過時是列出各分頁的 sitemap index
    /// </summary>
    /// <param name="baseUrl">網站根網址，例如 https://involver.tw</param>
    /// <param name="entries">所有網址</param>
    /// <param name="pageSize">單一 sitemap 的網址上限</param>
    /// <returns>UTF-8 編碼的 XML</returns>
    public static byte[] BuildRoot(string baseUrl, IReadOnlyList<SitemapEntry> entries, int pageSize = MaxUrlsPerSitemap)
    {
        if (entries.Count <= pageSize)
        {
            return BuildUrlSet(baseUrl, entries);
        }

        var pageCount = GetPageCount(entries.Count, pageSize);
        return Write(writer =>
        {
            writer.WriteStartElement("sitemapindex", Namespace);
            for (var page = 1; page <= pageCount; page++)
            {
                var lastModified = GetPage(entries, page, pageSize).Max(e => e.LastModified);
                writer.WriteStartElement("sitemap", Namespace);
                writer.WriteElementString("loc", Namespace, ToAbsoluteUrl(baseUrl, PagePath(page)));
                WriteLastModified(writer, lastModified);
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        });
    }

    /// <summary>
    /// 產生第幾頁的 sitemap（/sitemap-{page}.xml）
    /// </summary>
    /// <param name="baseUrl">網站根網址</param>
    /// <param name="entries">所有網址</param>
    /// <param name="page">頁碼，從 1 開始</param>
    /// <param name="pageSize">單一 sitemap 的網址上限</param>
    /// <returns>UTF-8 編碼的 XML；頁碼超出範圍時為 null</returns>
    public static byte[] BuildPage(string baseUrl, IReadOnlyList<SitemapEntry> entries, int page, int pageSize = MaxUrlsPerSitemap)
    {
        if (page < 1 || page > GetPageCount(entries.Count, pageSize))
        {
            return null;
        }

        return BuildUrlSet(baseUrl, GetPage(entries, page, pageSize).ToList());
    }

    /// <summary>
    /// 計算需要幾個 sitemap
    /// </summary>
    /// <param name="count">網址數</param>
    /// <param name="pageSize">單一 sitemap 的網址上限</param>
    /// <returns>sitemap 數，至少 1（沒有網址時仍回傳一個空的 sitemap）</returns>
    public static int GetPageCount(int count, int pageSize) => Math.Max(1, (count + pageSize - 1) / pageSize);

    /// <summary>
    /// 第幾頁 sitemap 的站內路徑
    /// </summary>
    /// <param name="page">頁碼，從 1 開始</param>
    /// <returns>例如 /sitemap-1.xml</returns>
    public static string PagePath(int page) => $"/sitemap-{page}.xml";

    /// <summary>
    /// 決定 sitemap 裡的網址要用哪個根網址：有設定時用設定值，否則用目前 request 的 scheme 與 host
    /// </summary>
    /// <remarks>
    /// App Service 的前端會先終止 TLS，容器收到的 request 可能是 http，所以 X-Forwarded-Proto 是 https 時也用 https。
    /// 這個 header 只用來升級成 https、不會降級，使用者偽造也只會讓網址變成 https。
    /// </remarks>
    /// <param name="configuredBaseUrl">設定的根網址（Sitemap:BaseUrl），可以是空的</param>
    /// <param name="request">目前的 request</param>
    /// <returns>結尾沒有 / 的根網址</returns>
    public static string ResolveBaseUrl(string configuredBaseUrl, HttpRequest request)
    {
        var baseUrl = string.IsNullOrWhiteSpace(configuredBaseUrl)
            ? $"{GetScheme(request)}://{request.Host}{request.PathBase}"
            : configuredBaseUrl.Trim();
        return baseUrl.TrimEnd('/');
    }

    /// <summary>
    /// request 是 https，或前端代理標示原本是 https 時用 https，否則沿用 request 的 scheme
    /// </summary>
    private static string GetScheme(HttpRequest request)
    {
        var forwardedProto = request.Headers["X-Forwarded-Proto"].ToString();
        return request.IsHttps || forwardedProto.Split(',')[0].Trim().Equals("https", StringComparison.OrdinalIgnoreCase)
            ? "https"
            : request.Scheme;
    }

    /// <summary>
    /// 把站內路徑接在根網址後面
    /// </summary>
    /// <param name="baseUrl">網站根網址</param>
    /// <param name="path">以 / 開頭的站內路徑</param>
    /// <returns>完整網址</returns>
    public static string ToAbsoluteUrl(string baseUrl, string path) => $"{baseUrl.TrimEnd('/')}{path}";

    /// <summary>
    /// 產生包含指定網址的 urlset
    /// </summary>
    private static byte[] BuildUrlSet(string baseUrl, IReadOnlyList<SitemapEntry> entries) => Write(writer =>
    {
        writer.WriteStartElement("urlset", Namespace);
        foreach (var entry in entries)
        {
            writer.WriteStartElement("url", Namespace);
            writer.WriteElementString("loc", Namespace, ToAbsoluteUrl(baseUrl, entry.Path));
            WriteLastModified(writer, entry.LastModified);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    });

    /// <summary>
    /// 取出第幾頁的網址
    /// </summary>
    private static IEnumerable<SitemapEntry> GetPage(IReadOnlyList<SitemapEntry> entries, int page, int pageSize)
        => entries.Skip((page - 1) * pageSize).Take(pageSize);

    /// <summary>
    /// 輸出 lastmod。資料庫的更新時間是伺服器當地時間，只輸出日期，不必處理時區
    /// </summary>
    private static void WriteLastModified(XmlWriter writer, DateTime? lastModified)
    {
        if (lastModified is DateTime value)
        {
            writer.WriteElementString("lastmod", Namespace, value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// 建立 UTF-8（不含 BOM）的 XML 文件
    /// </summary>
    private static byte[] Write(Action<XmlWriter> writeRoot)
    {
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false) };
        using (var writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartDocument();
            writeRoot(writer);
            writer.WriteEndDocument();
        }

        return stream.ToArray();
    }
}
