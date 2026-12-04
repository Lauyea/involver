using Involver.Extensions;

namespace Involver.Helpers;

/// <summary>
/// 估計文章與章節的閱讀時間
/// </summary>
public static class ReadingTimeHelper
{
    /// <summary>
    /// 每分鐘大約讀幾個字（中文的一般閱讀速度）
    /// </summary>
    public const int CharactersPerMinute = 450;

    /// <summary>
    /// 估計 HTML 內容的閱讀時間：去除標籤後的字數除以 <see cref="CharactersPerMinute"/>，無條件進位，至少 1 分鐘
    /// </summary>
    /// <param name="html">HTML 內容；可以是 null</param>
    /// <returns>閱讀時間（分鐘）；沒有內容時為 0</returns>
    public static int GetMinutes(string html)
    {
        var text = (html ?? string.Empty).ToPlainTextPreview(int.MaxValue);
        var length = text.Replace(" ", string.Empty).Length;
        return length == 0 ? 0 : (int)Math.Ceiling(length / (double)CharactersPerMinute);
    }
}
