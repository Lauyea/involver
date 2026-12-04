#nullable enable

namespace Involver.Helpers;

/// <summary>
/// 沒有圖片或圖片壞掉時用的預設圖。
/// 圖片標籤加上 <c>data-fallback-src</c>，site.js 在圖片載入失敗時換成這裡的網址。
/// </summary>
public static class ImagePlaceholder
{
    /// <summary>
    /// 預設頭像（網站內的圖片，不依賴外部服務）
    /// </summary>
    public const string Avatar = "/images/avatar-placeholder.svg";

    /// <summary>
    /// 作品的預設封面：同一部作品固定是同一張灰階圖
    /// </summary>
    /// <param name="isNovel">是否為小說（文章與小說用不同的種子）</param>
    /// <param name="id">作品 ID</param>
    /// <param name="width">寬度（px）</param>
    /// <param name="height">高度（px）</param>
    /// <returns>預設封面的網址</returns>
    public static string Cover(bool isNovel, int id, int width = 600, int height = 400) =>
        $"https://picsum.photos/seed/involver-{(isNovel ? "n" : "a")}{id}/{width}/{height}?grayscale";

    /// <summary>
    /// 有圖片就用圖片，沒有就用預設封面
    /// </summary>
    /// <param name="imageUrl">作品的封面網址；可以是 null</param>
    /// <param name="isNovel">是否為小說</param>
    /// <param name="id">作品 ID</param>
    /// <param name="width">預設封面的寬度（px）</param>
    /// <param name="height">預設封面的高度（px）</param>
    /// <returns>要顯示的封面網址</returns>
    public static string CoverOrDefault(string? imageUrl, bool isNovel, int id, int width = 600, int height = 400) =>
        string.IsNullOrEmpty(imageUrl) ? Cover(isNovel, id, width, height) : imageUrl;
}
