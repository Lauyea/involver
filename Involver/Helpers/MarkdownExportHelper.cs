#nullable enable

using ReverseMarkdown;

namespace Involver.Helpers;

/// <summary>
/// 把章節、評論等存在資料庫的內容轉成 Markdown（章節頁的「複製 Markdown」）
/// </summary>
public static class MarkdownExportHelper
{
    /// <summary>
    /// 把存放的內容轉成 Markdown。
    /// 舊的章節是純文字，用 CRLF 換行分段；頁面顯示時會把它換成 &lt;br /&gt;，轉換前也要先這樣做，
    /// 否則 HTML 轉換器會把換行當成空白，整篇黏成一段。
    /// </summary>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="content">存放的內容（HTML 或純文字）；可以是 null</param>
    /// <returns>Markdown，前後沒有空白行</returns>
    public static string FromStoredContent(Converter converter, string? content)
    {
        ArgumentNullException.ThrowIfNull(converter);
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        // 和章節頁顯示時一樣只換 CRLF：CKEditor 產生的 HTML 在標籤之間只有 LF，不會多出空行
        var html = content.Replace("\r\n", "<br />\r\n");
        return converter.Convert(html).Trim();
    }
}
