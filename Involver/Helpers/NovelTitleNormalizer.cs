#nullable enable

using System.Text;

namespace Involver.Helpers;

/// <summary>
/// 小說名稱的比對格式，用來判斷兩本小說是不是同一個名字。
/// 開頭的 [同人二創]、【原創】這類標籤不算名稱的一部分，其餘沿用 <see cref="TagNameNormalizer"/>：
/// 全形轉半形、不分大小寫、去掉空白與標點。處理完要完全相等才算同名，
/// 所以「Fate/ if Somewhere」和「Fate/ if Somewhere Another」算不同的名稱。
/// </summary>
public static class NovelTitleNormalizer
{
    /// <summary>
    /// 開頭可以去掉的標籤括號（NFKC 之後的寫法：全形的［］（）｛｝會先變成半形）。
    /// 「」『』《》常用來括住作品名本身，例如「《某作》外傳」，所以不在這裡。
    /// </summary>
    private static readonly Dictionary<char, char> TagBrackets = new()
    {
        ['['] = ']',
        ['('] = ')',
        ['{'] = '}',
        ['【'] = '】',
        ['〔'] = '〕',
        ['〖'] = '〗',
    };

    /// <summary>
    /// 統一小說名稱的比對格式：NFKC → 去掉開頭連續的標籤括號 → <see cref="TagNameNormalizer.Normalize"/>
    /// </summary>
    /// <param name="title">小說名稱</param>
    /// <returns>比對用的名稱；整個名稱都是標籤時，保留標籤裡的文字，不回傳空字串</returns>
    public static string Normalize(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var text = title.Normalize(NormalizationForm.FormKC);
        var withoutTags = StripLeadingTags(text);

        var normalized = TagNameNormalizer.Normalize(withoutTags);
        return normalized.Length > 0 ? normalized : TagNameNormalizer.Normalize(text);
    }

    /// <summary>
    /// 從現有的小說名稱裡找出和新名稱同名的一個
    /// </summary>
    /// <param name="title">新的小說名稱</param>
    /// <param name="existingTitles">現有的小說名稱</param>
    /// <returns>第一個同名的現有名稱；沒有同名時回傳 null</returns>
    public static string? FindDuplicate(string title, IEnumerable<string> existingTitles)
    {
        var normalized = Normalize(title);
        if (normalized.Length == 0)
        {
            return null;
        }

        return existingTitles.FirstOrDefault(t => Normalize(t) == normalized);
    }

    /// <summary>
    /// 去掉開頭連續的標籤括號，例如「[同人二創]【原創】 名稱」→「名稱」；括號沒有關上時就停下來
    /// </summary>
    /// <param name="text">已經 NFKC 的名稱</param>
    /// <returns>去掉標籤後的名稱</returns>
    private static string StripLeadingTags(string text)
    {
        var start = 0;
        while (true)
        {
            while (start < text.Length && char.IsWhiteSpace(text[start]))
            {
                start++;
            }

            if (start >= text.Length || !TagBrackets.TryGetValue(text[start], out var close))
            {
                break;
            }

            var end = FindClosingBracket(text, start, close);
            if (end < 0)
            {
                break;
            }

            start = end + 1;
        }

        return text[start..];
    }

    /// <summary>
    /// 找出和 <paramref name="open"/> 位置的括號配對的右括號，同一種括號可以巢狀，例如「[同人 [Fate] 二創]」
    /// </summary>
    /// <param name="text">名稱</param>
    /// <param name="open">左括號的位置</param>
    /// <param name="close">對應的右括號</param>
    /// <returns>右括號的位置；沒有關上時回傳 -1</returns>
    private static int FindClosingBracket(string text, int open, char close)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == text[open])
            {
                depth++;
            }
            else if (text[i] == close && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }
}
