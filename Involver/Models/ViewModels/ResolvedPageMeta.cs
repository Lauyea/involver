#nullable enable

namespace Involver.Models.ViewModels;

/// <summary>
/// 補上預設值、轉成完整網址之後，Layout 實際輸出的分享與搜尋資訊（Issue #297）
/// </summary>
/// <param name="Title">og:title</param>
/// <param name="Description">description 與 og:description（純文字）</param>
/// <param name="ImageUrl">og:image（完整網址）</param>
/// <param name="Url">og:url（完整網址）</param>
/// <param name="Type">og:type</param>
/// <param name="Robots">robots meta；null 時不輸出</param>
/// <param name="CanonicalUrl">canonical 網址；不公開的頁面（noindex）是 null，不輸出</param>
public sealed record ResolvedPageMeta(
    string Title,
    string Description,
    string ImageUrl,
    string Url,
    string Type,
    string? Robots,
    string? CanonicalUrl);
