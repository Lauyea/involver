#nullable enable

using System.Net;
using System.Text;

using DataAccess.Models;

using Involver.Models.ViewModels.Api;

using ReverseMarkdown;

namespace Involver.Helpers;

/// <summary>
/// 把章節、評論等存在資料庫的內容轉成 Markdown（章節頁的「複製 Markdown」）
/// </summary>
public static class MarkdownExportHelper
{
    /// <summary>
    /// 回覆者的帳號已經刪除時顯示的名稱，和安價面板的文字一致
    /// </summary>
    private const string DeletedUserName = "已刪除的帳號";

    /// <summary>
    /// 已封鎖的回覆用這段文字代替內容，和安價面板的文字一致
    /// </summary>
    private const string BlockedContent = "（已封鎖）";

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

    /// <summary>
    /// 把一則回覆轉成清單項目的文字「名稱：內容」。已封鎖的不輸出內容，帳號已刪除的用固定名稱代替
    /// </summary>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="message">回覆，要先載入 Profile</param>
    /// <returns>Markdown；第二行起有縮排，接在「- 」後面會留在同一個清單項目</returns>
    public static string FormatReply(Converter converter, Message message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var userName = message.Profile == null ? DeletedUserName : FromPlainText(converter, message.Profile.UserName);

        // 回覆在頁面上會保留換行（pre-wrap），瀏覽器送出的換行是 LF，先統一成 CRLF 才會轉成換行
        var content = message.Block
            ? BlockedContent
            : FromStoredContent(converter, message.Content.ReplaceLineEndings("\r\n"));
        return $"{userName}：{IndentContinuationLines(content)}";
    }

    /// <summary>
    /// 把一則評論的安價轉成 Markdown：狀態、擲骰結果、採用名單與備註，以及沒有採用的安價與理由；還沒抽選時只列出目前的安價
    /// </summary>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="summary">安價狀態，編號與擲骰結果以它為準</param>
    /// <param name="ankas">這則評論底下的安價回覆，要先載入 Profile</param>
    /// <returns>Markdown，前後沒有空白行</returns>
    public static string FormatAnka(Converter converter, AnkaSummaryDto summary, IEnumerable<Message> ankas)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var ordered = ankas.OrderBy(m => m.MessageID).ToList();
        var sb = new StringBuilder();

        if (!summary.IsDrawn)
        {
            sb.AppendLine(summary.IsOpen
                ? $"{summary.Deadline} 截止，目前 {summary.Count} 則"
                : $"{summary.Deadline} 截止，共 {summary.Count} 則，還沒抽選");
            sb.AppendLine();
            foreach (var anka in ordered)
            {
                sb.AppendLine($"- {FormatReply(converter, anka)}");
            }

            return sb.ToString().Trim();
        }

        sb.AppendLine($"{summary.Deadline} 截止，{summary.DrawnAt} 抽選，採用 {summary.Sides} 則");
        sb.AppendLine();
        sb.AppendLine($"擲骰 1D{summary.Sides}：{summary.DrawnNumber}，抽中 #{summary.DrawnNumber}");
        sb.AppendLine();

        var entryById = summary.Entries.ToDictionary(e => e.MessageId);
        foreach (var anka in ordered.Where(m => entryById.ContainsKey(m.MessageID)))
        {
            var entry = entryById[anka.MessageID];
            var label = entry.IsDrawn ? $"**#{entry.Number} 抽中**" : $"#{entry.Number}";
            sb.AppendLine($"- {label} {FormatReply(converter, anka)}");
            if (!string.IsNullOrWhiteSpace(entry.Note))
            {
                sb.AppendLine($"  - 作者備註：{FromPlainText(converter, entry.Note)}");
            }
        }

        var rejected = ordered.Where(m => !entryById.ContainsKey(m.MessageID)).ToList();
        if (rejected.Count != 0)
        {
            sb.AppendLine();
            sb.AppendLine($"沒有採用的安價（{rejected.Count} 則）：");
            sb.AppendLine();
            foreach (var anka in rejected)
            {
                sb.AppendLine($"- {FormatReply(converter, anka)}");
                if (!string.IsNullOrWhiteSpace(anka.AnkaReviewNote))
                {
                    sb.AppendLine($"  - 未採用的理由：{FromPlainText(converter, anka.AnkaReviewNote)}");
                }
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// 把沒有消毒過的單行純文字（名稱、理由）轉成 Markdown：先跳脫 HTML，使用者打的標籤與符號會原樣顯示
    /// </summary>
    /// <param name="converter">HTML 轉 Markdown 的轉換器</param>
    /// <param name="text">純文字</param>
    /// <returns>Markdown</returns>
    private static string FromPlainText(Converter converter, string text) =>
        FromStoredContent(converter, WebUtility.HtmlEncode(text));

    /// <summary>
    /// 第二行起縮排兩格，讓多行內容留在同一個清單項目；空白行不縮排
    /// </summary>
    /// <param name="markdown">清單項目的內容</param>
    /// <returns>縮排後的內容</returns>
    private static string IndentContinuationLines(string markdown)
    {
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        return string.Join(Environment.NewLine, lines.Select((line, index) =>
            index == 0 || string.IsNullOrWhiteSpace(line) ? line : $"  {line}"));
    }
}
