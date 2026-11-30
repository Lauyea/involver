using System.Text;

namespace Involver.Models.ViewModels.Emails;

/// <summary>
/// 「點按鈕完成一個動作」的信件內容（驗證 Email、重設密碼、確認新 Email）。
/// HTML 版由 <c>Views/Emails/ActionEmail.cshtml</c> 產生，純文字版由 <see cref="ToPlainText"/> 產生。
/// </summary>
public class ActionEmailViewModel
{
    /// <summary>
    /// 收件匣列表中，主旨後面顯示的預覽文字。
    /// </summary>
    public required string Preheader { get; init; }

    /// <summary>
    /// 信件標題。
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 開頭的稱呼，例如「alice 你好：」。
    /// </summary>
    public required string Greeting { get; init; }

    /// <summary>
    /// 說明段落。
    /// </summary>
    public required IReadOnlyList<string> Paragraphs { get; init; }

    /// <summary>
    /// 按鈕文字。
    /// </summary>
    public required string ButtonText { get; init; }

    /// <summary>
    /// 按鈕連到的網址（含驗證碼）。
    /// </summary>
    public required string ActionUrl { get; init; }

    /// <summary>
    /// 按鈕下方的補充說明，例如連結有效期限、「不是你本人操作可以忽略」。
    /// </summary>
    public required IReadOnlyList<string> Notes { get; init; }

    /// <summary>
    /// 網站首頁網址。
    /// </summary>
    public required string SiteUrl { get; init; }

    /// <summary>
    /// 頁尾的聯絡信箱。
    /// </summary>
    public required string SupportEmail { get; init; }

    /// <summary>
    /// 產生純文字版的信件內容。
    /// </summary>
    /// <returns>純文字內容</returns>
    public string ToPlainText()
    {
        var text = new StringBuilder();
        text.AppendLine(Greeting).AppendLine();

        foreach (var paragraph in Paragraphs)
        {
            text.AppendLine(paragraph).AppendLine();
        }

        text.AppendLine($"{ButtonText}：").AppendLine(ActionUrl).AppendLine();

        foreach (var note in Notes)
        {
            text.AppendLine(note);
        }

        text.AppendLine()
            .AppendLine("--")
            .AppendLine($"Involver {SiteUrl}")
            .Append($"有任何問題，請寄信到 {SupportEmail}");

        return text.ToString();
    }
}
