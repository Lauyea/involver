#nullable enable

using System.Text.RegularExpressions;

namespace Involver.Helpers;

/// <summary>
/// 把外部圖床的原圖網址換成縮圖網址，卡片等小尺寸的位置不必下載原圖。
/// 目前只處理 Imgur：檔名後面加上尺寸字母就是縮圖（例如 <c>abc1234.jpg</c> → <c>abc1234l.jpg</c>）。
/// </summary>
public static partial class ImageThumbnail
{
    /// <summary>
    /// Imgur 的大縮圖，長邊最多 640 px：卡片顯示寬度約 260～320 px，高解析度螢幕也夠清楚
    /// </summary>
    public const char ImgurLarge = 'l';

    /// <summary>
    /// 換成 Imgur 縮圖；不是 Imgur 的圖片、動畫（GIF、影片）或已經是縮圖的網址原樣回傳
    /// </summary>
    /// <param name="imageUrl">圖片網址；可以是 null</param>
    /// <param name="size">Imgur 的尺寸字母（s、b、t、m、l、h）</param>
    /// <returns>縮圖網址，或原本的網址</returns>
    public static string? Imgur(string? imageUrl, char size = ImgurLarge)
    {
        if (string.IsNullOrEmpty(imageUrl))
        {
            return imageUrl;
        }

        var match = ImgurImageRegex().Match(imageUrl);
        if (!match.Success)
        {
            return imageUrl;
        }

        // Imgur 的圖片 ID 是 5 或 7 個字元；其他長度可能已經帶著尺寸字母
        return $"{match.Groups["prefix"].Value}{match.Groups["id"].Value}{size}{match.Groups["rest"].Value}";
    }

    /// <summary>
    /// i.imgur.com 上的靜態圖片（jpg、jpeg、png、webp），ID 為 5 或 7 個英數字元，可以帶查詢字串
    /// </summary>
    [GeneratedRegex(@"^(?<prefix>https?://i\.imgur\.com/)(?<id>[A-Za-z0-9]{5}|[A-Za-z0-9]{7})(?<rest>\.(?:jpe?g|png|webp)(?:\?.*)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImgurImageRegex();
}
