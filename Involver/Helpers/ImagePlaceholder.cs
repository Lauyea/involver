#nullable enable

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Involver.Helpers;

/// <summary>
/// 沒有圖片或圖片壞掉時用的預設圖。
/// 圖片標籤加上 <c>data-fallback-src</c>，site.js 在圖片載入失敗時換成這裡的網址。
/// 預設頭像與封面都在網站內產生成 SVG 的 data URI：不連外部服務，也不會把使用者的電子郵件放進網址。
/// </summary>
public static class ImagePlaceholder
{
    /// <summary>
    /// 預設頭像（網站內的圖片，不依賴外部服務）
    /// </summary>
    public const string Avatar = "/images/avatar-placeholder.svg";

    /// <summary>
    /// identicon 一邊的格數
    /// </summary>
    private const int IdenticonCells = 5;

    /// <summary>
    /// 預設封面的幾何圖形數量
    /// </summary>
    private const int CoverShapes = 7;

    /// <summary>
    /// 使用者的預設頭像：依使用者 ID 產生的左右對稱方格圖，同一個人固定是同一張
    /// </summary>
    /// <param name="userId">使用者 ID；null 或空字串時回傳 <see cref="Avatar"/></param>
    /// <returns>SVG 的 data URI</returns>
    public static string Identicon(string? userId)
    {
        if (string.IsNullOrEmpty(userId))
        {
            return Avatar;
        }

        var hash = Hash($"avatar:{userId}");
        var hue = ((hash[0] << 8) | hash[1]) % 360;
        var path = new StringBuilder();
        var half = (IdenticonCells + 1) / 2;
        var cellIndex = 0;

        for (var x = 0; x < half; x++)
        {
            for (var y = 0; y < IdenticonCells; y++, cellIndex++)
            {
                // 從第 3 個 byte 開始逐位元決定格子要不要塗色
                var bit = (hash[2 + (cellIndex / 8)] >> (cellIndex % 8)) & 1;
                if (bit == 0)
                {
                    continue;
                }

                // 外圍留半格邊距，所以座標加 1
                path.Append(CultureInfo.InvariantCulture, $"M{x + 1} {y + 1}h1v1h-1z");
                var mirrorX = IdenticonCells - 1 - x;
                if (mirrorX != x)
                {
                    path.Append(CultureInfo.InvariantCulture, $"M{mirrorX + 1} {y + 1}h1v1h-1z");
                }
            }
        }

        var size = IdenticonCells + 2;
        var svg = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {size} {size}' shape-rendering='crispEdges'>"
            + $"<rect width='{size}' height='{size}' fill='hsl({hue} 35% 90%)'/>"
            + $"<path fill='hsl({hue} 45% 40%)' d='{path}'/></svg>";
        return ToDataUri(svg);
    }

    /// <summary>
    /// 有設定頭像就用頭像，沒有就用依使用者 ID 產生的預設頭像
    /// </summary>
    /// <param name="imageUrl">使用者設定的頭像網址；可以是 null</param>
    /// <param name="userId">使用者 ID</param>
    /// <returns>要顯示的頭像網址</returns>
    public static string AvatarOrDefault(string? imageUrl, string? userId) =>
        string.IsNullOrEmpty(imageUrl) ? Identicon(userId) : imageUrl;

    /// <summary>
    /// 作品的預設封面：依作品 ID 產生的灰階幾何圖樣，同一部作品固定是同一張
    /// </summary>
    /// <param name="isNovel">是否為小說（文章與小說用不同的種子）</param>
    /// <param name="id">作品 ID</param>
    /// <param name="width">寬度（px）</param>
    /// <param name="height">高度（px）</param>
    /// <returns>SVG 的 data URI</returns>
    public static string Cover(bool isNovel, int id, int width = 600, int height = 400)
    {
        var hash = Hash($"cover:{(isNovel ? "n" : "a")}{id}");
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}'>");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width='{width}' height='{height}' fill='{Gray(150 + (hash[0] % 40))}'/>");

        var shorter = Math.Min(width, height);
        for (var i = 0; i < CoverShapes; i++)
        {
            // 每個圖形用 4 個 byte：位置 x、位置 y、大小、灰階
            var b = 1 + (i * 4);
            var cx = hash[b] * width / 255;
            var cy = hash[b + 1] * height / 255;
            var radius = (shorter / 6) + (hash[b + 2] * shorter / 2 / 255);
            var fill = Gray(90 + (hash[b + 3] % 150));

            if (hash[b + 2] % 2 == 0)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<circle cx='{cx}' cy='{cy}' r='{radius}' fill='{fill}' fill-opacity='.55'/>");
            }
            else
            {
                var angle = hash[b + 3] % 90;
                svg.Append(CultureInfo.InvariantCulture,
                    $"<rect x='{cx - radius}' y='{cy - radius}' width='{radius * 2}' height='{radius * 2}' fill='{fill}' fill-opacity='.55' transform='rotate({angle} {cx} {cy})'/>");
            }
        }

        svg.Append("</svg>");
        return ToDataUri(svg.ToString());
    }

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

    /// <summary>
    /// 固定的雜湊：程式重啟或換機器結果都一樣（<see cref="string.GetHashCode()"/> 每次啟動都會變）
    /// </summary>
    /// <param name="seed">種子字串</param>
    /// <returns>32 個 byte 的 SHA-256 雜湊</returns>
    private static byte[] Hash(string seed) => SHA256.HashData(Encoding.UTF8.GetBytes($"involver-{seed}"));

    /// <summary>
    /// 灰階顏色
    /// </summary>
    /// <param name="level">亮度，0～255</param>
    /// <returns>rgb() 顏色字串</returns>
    private static string Gray(int level) => string.Create(CultureInfo.InvariantCulture, $"rgb({level} {level} {level})");

    /// <summary>
    /// 把 SVG 轉成 data URI。用 Base64，放進 HTML 屬性、JSON 或 Vue 綁定都不必再跳脫。
    /// </summary>
    /// <param name="svg">SVG 原始碼</param>
    /// <returns>data URI</returns>
    private static string ToDataUri(string svg) =>
        $"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(svg))}";
}
