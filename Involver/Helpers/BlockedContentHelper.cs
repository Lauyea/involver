using Involver.Extensions;

namespace Involver.Helpers;

/// <summary>
/// 被封鎖的評論與回覆，在評論區以外的地方（個人頁的互動、留言、贊同）只顯示這段文字。
/// 評論區另外處理：預設摺疊，讀者可以按「顯示」展開
/// </summary>
public static class BlockedContentHelper
{
    /// <summary>
    /// 取代內容的文字
    /// </summary>
    public const string Placeholder = "本留言已被封鎖。";

    /// <summary>
    /// 評論或回覆的純文字預覽；被封鎖時不輸出內容
    /// </summary>
    /// <param name="content">內容（HTML）</param>
    /// <param name="isBlocked">是否被封鎖</param>
    /// <param name="length">最多幾個字</param>
    /// <returns>可以直接顯示的預覽</returns>
    public static string Preview(string content, bool isBlocked, int length)
    {
        return isBlocked ? Placeholder : content.ToPlainTextPreview(length);
    }
}
