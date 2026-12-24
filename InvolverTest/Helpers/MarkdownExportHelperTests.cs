using System.Linq;

using DataAccess.Models;

using Involver.Helpers;
using Involver.Models.ViewModels.Api;

using NUnit.Framework;

using ReverseMarkdown;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="MarkdownExportHelper"/> 的測試
/// </summary>
[TestFixture]
public class MarkdownExportHelperTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void FromStoredContent_WhenNoContent_ReturnsEmpty(string? content)
    {
        Assert.That(MarkdownExportHelper.FromStoredContent(new Converter(), content), Is.Empty);
    }

    [Test]
    public void FromStoredContent_WithPlainTextLines_KeepsLineBreaks()
    {
        var markdown = MarkdownExportHelper.FromStoredContent(new Converter(), "第一行\r\n第二行\r\n\r\n第三段");

        var lines = markdown.Split('\n').Select(l => l.Trim()).ToList();
        Assert.That(lines, Is.EqualTo(new[] { "第一行", "第二行", string.Empty, "第三段" }));
    }

    [Test]
    public void FromStoredContent_WithEditorHtml_ConvertsParagraphs()
    {
        var markdown = MarkdownExportHelper.FromStoredContent(new Converter(), "<p>第一段</p>\n<p><strong>第二段</strong></p>");

        Assert.That(markdown, Does.StartWith("第一段"));
        Assert.That(markdown, Does.Contain("**第二段**"));
        Assert.That(markdown, Does.Not.Contain("<br"));
    }

    [Test]
    public void FormatReply_WithMultipleLines_IndentsContinuationLines()
    {
        var reply = MarkdownExportHelper.FormatReply(new Converter(), CreateMessage(1, "第一行\n第二行\n\n第三段"));

        var lines = reply.Split('\n').Select(l => l.TrimEnd()).ToList();
        Assert.That(lines, Is.EqualTo(new[] { "reader：第一行", "  第二行", string.Empty, "  第三段" }));
    }

    [Test]
    public void FormatReply_WhenBlockedAndAccountDeleted_ShowsPlaceholders()
    {
        var message = CreateMessage(1, "違規內容");
        message.Block = true;
        message.Profile = null;

        Assert.That(MarkdownExportHelper.FormatReply(new Converter(), message), Is.EqualTo("已刪除的帳號：（已封鎖）"));
    }

    [Test]
    public void FormatAnka_AfterDraw_ListsRollAdoptedAndRejectedWithReason()
    {
        var rejected = CreateMessage(2, "炸掉城門");
        rejected.IsAnkaAdopted = false;
        rejected.AnkaReviewNote = "和 <b>設定</b> *衝突*";
        var summary = new AnkaSummaryDto
        {
            Deadline = "2026/12/20 12:00",
            DrawnAt = "2026/12/20 12:30",
            IsDrawn = true,
            Count = 3,
            Sides = 2,
            DrawnNumber = 2,
            RejectedCount = 1,
            Entries =
            [
                new AnkaEntryDto { Number = 1, MessageId = 1 },
                new AnkaEntryDto { Number = 2, MessageId = 3, IsDrawn = true }
            ]
        };

        var markdown = MarkdownExportHelper.FormatAnka(new Converter(), summary, [CreateMessage(3, "往南走"), rejected, CreateMessage(1, "往北走")]);

        var lines = markdown.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        Assert.That(lines.Take(6), Is.EqualTo(new[]
        {
            "2026/12/20 12:00 截止，2026/12/20 12:30 抽選，採用 2 則",
            "擲骰 1D2：2，抽中 #2",
            "- #1 reader：往北走",
            "- **#2 抽中** reader：往南走",
            "沒有採用的安價（1 則）：",
            "- reader：炸掉城門"
        }));

        // 理由是純文字：標籤與 Markdown 符號要跳脫，不能變成格式
        Assert.That(lines[6], Does.StartWith("  - 未採用的理由：和 "));
        Assert.That(lines[6], Does.Contain("\\*衝突\\*"));
        Assert.That(lines[6], Does.Not.Contain("**設定**"));
    }

    [Test]
    public void FormatAnka_WithAdoptNote_ListsNoteUnderAdoptedAnka()
    {
        var summary = new AnkaSummaryDto
        {
            IsDrawn = true,
            Sides = 1,
            DrawnNumber = 1,
            Entries = [new AnkaEntryDto { Number = 1, MessageId = 1, IsDrawn = true, Note = "用 *觀察* 3" }]
        };

        var markdown = MarkdownExportHelper.FormatAnka(new Converter(), summary, [CreateMessage(1, "往北走")]);

        var lines = markdown.Split('\n').Select(l => l.TrimEnd()).ToList();
        Assert.That(lines[^2], Is.EqualTo("- **#1 抽中** reader：往北走"));
        Assert.That(lines[^1], Is.EqualTo("  - 作者備註：用 \\*觀察\\* 3"));
    }

    [TestCase(true, "2026/12/20 12:00 截止，目前 1 則")]
    [TestCase(false, "2026/12/20 12:00 截止，共 1 則，還沒抽選")]
    public void FormatAnka_BeforeDraw_ListsAnkasWithoutNumbers(bool isOpen, string expectedStatus)
    {
        var summary = new AnkaSummaryDto { Deadline = "2026/12/20 12:00", IsOpen = isOpen, Count = 1 };

        var markdown = MarkdownExportHelper.FormatAnka(new Converter(), summary, [CreateMessage(1, "往北走")]);

        Assert.That(markdown, Does.StartWith(expectedStatus));
        Assert.That(markdown, Does.EndWith("- reader：往北走"));
        Assert.That(markdown, Does.Not.Contain("擲骰"));
    }

    /// <summary>
    /// 建立讀者的回覆
    /// </summary>
    /// <param name="id">回覆 ID</param>
    /// <param name="content">內容</param>
    /// <returns>回覆</returns>
    private static Message CreateMessage(int id, string content) => new()
    {
        MessageID = id,
        Content = content,
        Profile = new Profile { ProfileID = "reader", UserName = "reader" }
    };
}
