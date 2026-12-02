namespace Involver.Services.Sitemap;

/// <summary>
/// sitemap 裡的一個網址
/// </summary>
/// <param name="Path">站內路徑，以 / 開頭，例如 /Novels/Details/12</param>
/// <param name="LastModified">最後更新時間；沒有時為 null，sitemap 不輸出 lastmod</param>
public sealed record SitemapEntry(string Path, DateTime? LastModified);
