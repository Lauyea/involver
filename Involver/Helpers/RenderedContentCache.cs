using System.Runtime.InteropServices;
using System.Security.Cryptography;

using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Html;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Helpers;

/// <summary>
/// 章節與文章的內文算好之後的結果
/// </summary>
/// <param name="Html">消毒過的內文，頁面直接輸出，不必再消毒</param>
/// <param name="Toc">目錄；章節沒有目錄，固定是空的</param>
/// <param name="ReadingMinutes">估計的閱讀時間（分鐘）；沒有內容時為 0</param>
public sealed record RenderedContent(IHtmlContent Html, IReadOnlyList<TocItem> Toc, int ReadingMinutes);

/// <summary>
/// 保存章節與文章算好的內文：消毒要解析整篇 HTML，是詳情頁最耗 CPU 的一步，而內容只有在作者編輯時才會變。
/// 鍵是內文的 SHA-256，不是作品 ID：內文改了就是另一個鍵，不會讀到舊的，也不必在編輯時清除；
/// 呼叫端一定要先有內文才查得到，所以要先通過可見性檢查，把內文讀出來之後才呼叫。
/// </summary>
public sealed class RenderedContentCache : IDisposable
{
    /// <summary>
    /// 全部結果最多占用的記憶體（位元組，估計值）。滿了就先不存新的，並淘汰最久沒用到的
    /// </summary>
    public const long SizeLimitBytes = 4 * 1024 * 1024;

    /// <summary>
    /// 多久沒有人看就移除
    /// </summary>
    public static readonly TimeSpan SlidingExpiration = TimeSpan.FromHours(24);

    /// <summary>
    /// 一筆結果除了文字以外的大小（鍵、物件與快取本身的欄位，位元組，估計值）
    /// </summary>
    private const int EntryOverheadBytes = 1024;

    /// <summary>
    /// 一個目錄項目除了文字以外的大小（位元組，估計值）
    /// </summary>
    private const int TocItemOverheadBytes = 100;

    /// <summary>
    /// 自己一個快取，不和其他功能共用 IMemoryCache：設了大小上限的快取，每一筆都要標大小
    /// </summary>
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = SizeLimitBytes });

    /// <summary>
    /// 目前存了幾筆
    /// </summary>
    public int Count => _cache.Count;

    /// <summary>
    /// 章節的內文：消毒過，標題沒有錨點
    /// </summary>
    /// <param name="content">章節的原始內文，可以是 null</param>
    /// <returns>算好的內文</returns>
    public RenderedContent GetEpisode(string content) => GetOrRender("episode", content, source =>
        new RenderedContent(new HtmlString(CustomHtmlSanitizer.SanitizeHtml(source)), [], ReadingTimeHelper.GetMinutes(content)));

    /// <summary>
    /// 文章的內文：消毒過，標題帶有錨點，並附上目錄
    /// </summary>
    /// <param name="content">文章的原始內文，可以是 null</param>
    /// <returns>算好的內文</returns>
    public RenderedContent GetArticle(string content) => GetOrRender("article", content, source =>
    {
        var toc = TableOfContentsHelper.Generate(source, out var html);
        return new RenderedContent(html, toc, ReadingTimeHelper.GetMinutes(content));
    });

    /// <inheritdoc />
    public void Dispose() => _cache.Dispose();

    /// <summary>
    /// 從快取取得結果，沒有就計算並存入
    /// </summary>
    /// <param name="kind">輸出的種類；同一份內文在章節與文章的輸出不同，要分開存</param>
    /// <param name="content">原始內文</param>
    /// <param name="render">計算結果；傳入的是換行已經轉成 br 的內文</param>
    /// <returns>算好的內文</returns>
    private RenderedContent GetOrRender(string kind, string content, Func<string, RenderedContent> render)
    {
        if (string.IsNullOrEmpty(content))
        {
            return new RenderedContent(HtmlString.Empty, [], 0);
        }

        var hash = Convert.ToBase64String(SHA256.HashData(MemoryMarshal.AsBytes(content.AsSpan())));
        var key = (kind, hash);
        if (_cache.TryGetValue(key, out RenderedContent cached))
        {
            return cached;
        }

        var rendered = render(content.Replace("\r\n", "<br />"));
        _cache.Set(key, rendered, new MemoryCacheEntryOptions
        {
            Size = EstimateSize(rendered),
            SlidingExpiration = SlidingExpiration,
        });
        return rendered;
    }

    /// <summary>
    /// 估計一筆結果占用的記憶體：文字每個字元 2 個位元組，再加上固定的部分
    /// </summary>
    /// <param name="rendered">算好的內文</param>
    /// <returns>位元組數</returns>
    private static long EstimateSize(RenderedContent rendered) =>
        EntryOverheadBytes
        + (rendered.Html.ToString()!.Length * (long)sizeof(char))
        + rendered.Toc.Sum(t => TocItemOverheadBytes + ((t.Id.Length + t.Text.Length) * (long)sizeof(char)));
}
