#nullable enable

using Involver.Extensions;
using Involver.Models.ViewModels;

using Microsoft.AspNetCore.WebUtilities;

namespace Involver.Helpers;

/// <summary>
/// Issue #297：把頁面提供的 <see cref="PageMeta"/> 補上網站預設值，轉成 Layout 輸出用的 <see cref="ResolvedPageMeta"/>。
/// 只做字串處理，不讀資料庫，方便單元測試。
/// </summary>
public static class PageMetaBuilder
{
    /// <summary>
    /// 網站名稱（og:site_name）
    /// </summary>
    public const string SiteName = "Involver";

    /// <summary>
    /// 頁面沒有提供描述時用的網站描述
    /// </summary>
    public const string DefaultDescription = "Involver 是讀者參與的創作平台：作者發布章節與投票，讀者的選擇決定故事的下一頁。";

    /// <summary>
    /// 頁面沒有提供圖片時用的預設分享圖（1200×630）
    /// </summary>
    public const string DefaultImagePath = "/images/og-default.png";

    /// <summary>
    /// 描述最多保留的字數。搜尋結果與分享卡片大約只顯示前 80～160 字
    /// </summary>
    public const int DescriptionMaxLength = 150;

    /// <summary>
    /// 不公開的頁面用的 robots 內容
    /// </summary>
    public const string PrivateRobots = "noindex, nofollow";

    /// <summary>
    /// 不公開的路徑前綴：登入與帳號設定、管理者後台、創作者中心、試閱
    /// </summary>
    private static readonly string[] PrivatePathPrefixes =
    [
        "/Identity/Account",
        "/Admin",
        "/Creator",
        "/Preview",
    ];

    /// <summary>
    /// 路徑中出現就視為不公開的頁面名稱：新增、編輯、刪除
    /// </summary>
    private static readonly HashSet<string> PrivatePageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Create",
        "Edit",
        "Delete",
    };

    /// <summary>
    /// canonical 要去掉的追蹤參數（分享來源、廣告點擊）；<c>utm_</c> 開頭的另外處理
    /// </summary>
    private static readonly HashSet<string> TrackingQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ref",
        "fbclid",
        "gclid",
    };

    /// <summary>
    /// 把 HTML 內容轉成描述用的純文字
    /// </summary>
    /// <param name="html">HTML 或純文字內容</param>
    /// <returns>截斷後的純文字；內容是空的時候是空字串</returns>
    public static string Describe(string? html) => (html ?? string.Empty).ToPlainTextPreview(DescriptionMaxLength);

    /// <summary>
    /// 在內容摘要前面加上一段純文字（例如「投票進行中：…」），合計不超過 <see cref="DescriptionMaxLength"/> 字
    /// </summary>
    /// <param name="prefix">放在前面的純文字</param>
    /// <param name="html">HTML 或純文字內容</param>
    /// <returns>前綴加上截斷後的內容摘要</returns>
    public static string Describe(string prefix, string? html)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return Describe(html);
        }

        // 前綴本身就太長時只留前綴。前綴是純文字，直接截斷，不經過 HTML 解析（否則「<選項A>」這類文字會被當成標籤吃掉）
        if (prefix.Length >= DescriptionMaxLength)
        {
            var cut = DescriptionMaxLength;
            if (char.IsHighSurrogate(prefix[cut - 1]))
            {
                cut--;
            }

            return prefix[..cut] + "...";
        }

        return prefix + (html ?? string.Empty).ToPlainTextPreview(DescriptionMaxLength - prefix.Length);
    }

    /// <summary>
    /// 補上預設值並轉成完整網址
    /// </summary>
    /// <param name="meta">頁面提供的資訊；null 時全部用預設值</param>
    /// <param name="pageTitle">頁面的標題（<c>ViewData["Title"]</c>），頁面沒有提供 og:title 時使用</param>
    /// <param name="baseUrl">網站根網址，結尾沒有 /，例如 <c>https://involver.tw</c></param>
    /// <param name="path">目前 request 的路徑</param>
    /// <param name="query">目前 request 的查詢字串</param>
    /// <returns>Layout 要輸出的值</returns>
    public static ResolvedPageMeta Resolve(PageMeta? meta, string? pageTitle, string baseUrl, PathString path, QueryString query)
    {
        var robots = meta?.Robots ?? (IsPrivatePath(path) ? PrivateRobots : null);
        var isIndexable = robots is null || !robots.Contains("noindex", StringComparison.OrdinalIgnoreCase);

        var title = !string.IsNullOrWhiteSpace(meta?.Title)
            ? meta.Title.Trim()
            : string.IsNullOrWhiteSpace(pageTitle) ? SiteName : $"{SiteName} - {pageTitle.Trim()}";

        var description = !string.IsNullOrWhiteSpace(meta?.Description)
            ? meta.Description.Trim()
            : DefaultDescription;

        var imageUrl = ToAbsoluteUrl(meta?.ImageUrl, baseUrl) ?? baseUrl + DefaultImagePath;

        // 不公開的頁面不輸出 canonical，og:url 也不帶查詢字串（避免把試閱權杖以外的參數再公開一次）
        string? canonicalUrl = null;
        if (isIndexable)
        {
            canonicalUrl = !string.IsNullOrWhiteSpace(meta?.CanonicalPath)
                ? baseUrl + meta.CanonicalPath
                : baseUrl + path.Value + RemoveTrackingQuery(query).Value;
        }

        return new ResolvedPageMeta(
            title,
            description,
            imageUrl,
            canonicalUrl ?? baseUrl + path.Value,
            string.IsNullOrWhiteSpace(meta?.Type) ? "website" : meta.Type,
            robots,
            canonicalUrl);
    }

    /// <summary>
    /// 是否為不公開的頁面：登入與帳號設定、管理者後台、創作者中心、試閱，以及新增、編輯、刪除頁
    /// </summary>
    /// <param name="path">request 的路徑</param>
    /// <returns>不公開時是 true</returns>
    public static bool IsPrivatePath(PathString path)
    {
        if (!path.HasValue)
        {
            return false;
        }

        if (PrivatePathPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return path.Value!
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(PrivatePageNames.Contains);
    }

    /// <summary>
    /// 把圖片網址轉成完整網址：站內路徑接上根網址，<c>//</c> 開頭的補上 https；不是 http(s) 的網址不採用
    /// </summary>
    /// <param name="url">圖片網址</param>
    /// <param name="baseUrl">網站根網址</param>
    /// <returns>完整網址；無法使用時是 null</returns>
    public static string? ToAbsoluteUrl(string? url, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Trim();
        if (url.StartsWith("//", StringComparison.Ordinal))
        {
            url = "https:" + url;
        }
        else if (url.StartsWith('/'))
        {
            return baseUrl + url;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri
            : null;
    }

    /// <summary>
    /// 去掉追蹤用的查詢參數（<c>ref</c>、<c>fbclid</c>、<c>gclid</c>、<c>utm_*</c>），其餘參數依原本順序保留
    /// </summary>
    /// <param name="query">原本的查詢字串</param>
    /// <returns>去掉追蹤參數的查詢字串；沒有參數時是空的</returns>
    public static QueryString RemoveTrackingQuery(QueryString query)
    {
        if (!query.HasValue)
        {
            return QueryString.Empty;
        }

        var kept = QueryHelpers.ParseQuery(query.Value)
            .Where(pair => !TrackingQueryKeys.Contains(pair.Key)
                && !pair.Key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value, (pair, value) => new KeyValuePair<string, string?>(pair.Key, value))
            .ToList();

        return kept.Count == 0 ? QueryString.Empty : QueryString.Create(kept);
    }
}
