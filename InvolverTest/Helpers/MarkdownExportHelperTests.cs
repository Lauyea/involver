using System;
using System.Collections.Generic;
using System.Linq;

using DataAccess.Common;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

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
    public void FromStoredContent_WithDisallowedHtml_ExportsSanitizedContent()
    {
        var markdown = MarkdownExportHelper.FromStoredContent(new Converter(), "<p onclick=\"a()\">第一段</p><script>a()</script><p>第二段</p>");

        Assert.That(markdown, Does.Contain("第一段").And.Contain("第二段"));
        Assert.That(markdown, Does.Not.Contain("a()"));
    }

    [TestCase("<div>")]
    [TestCase("<b>")]
    [TestCase("<blockquote>")]
    [TestCase("<pre>")]
    [TestCase("<pre></a>")]
    public void FromStoredContent_WithDeeplyNestedContent_KeepsOpeningText(string tag)
    {
        var content = "<p>開頭</p>" + string.Concat(Enumerable.Repeat(tag, 65_000 / tag.Length)) + "結尾";

        var markdown = MarkdownExportHelper.FromStoredContent(new Converter(), content);

        Assert.That(markdown, Does.Contain("開頭"));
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

    [Test]
    public void FormatVoting_WhenEnded_ListsVotesAndMarksChosenOption()
    {
        var voting = new Voting { Title = "往*哪*走", Policy = PolicyType.Equality, Limit = LimitType.Time, DeadLine = new DateTime(2026, 12, 24, 18, 0, 0), End = true };

        var markdown = MarkdownExportHelper.FormatVoting(new Converter(), voting, [new OptionTally(1, "往北走", 1, 0), new OptionTally(2, "往南走", 2, 0), new OptionTally(3, "留下", 0, 0)]);

        // 標題是純文字，Markdown 符號要跳脫
        Assert.That(GetLines(markdown), Is.EqualTo(new[]
        {
            "**往\\*哪\\*走**",
            "2026/12/24 18:00 截止，共 3 票",
            "- 往北走：1 票（33%）",
            "- 往南走：2 票（67%），**被選中**",
            "- 留下：0 票（0%）"
        }));
    }

    [Test]
    public void FormatVoting_WhenLibertyVotingTies_ShowsCoinsAndTie()
    {
        var voting = new Voting { Title = "支持誰", Policy = PolicyType.Liberty, Limit = LimitType.Value, CoinLimit = 60, End = true };

        var markdown = MarkdownExportHelper.FormatVoting(new Converter(), voting, [new OptionTally(1, "甲", 1, 30), new OptionTally(2, "乙", 1, 30)]);

        Assert.That(GetLines(markdown), Is.EqualTo(new[]
        {
            "**支持誰**",
            "投票已截止，共 2 票",
            "- 甲：30 In 幣（50%），**一樣多票**",
            "- 乙：30 In 幣（50%），**一樣多票**"
        }));
    }

    [TestCase(LimitType.Time, "投票中，2026/12/24 18:00 截止，目前 2 票")]
    [TestCase(LimitType.Number, "投票中，滿 10 票截止，目前 2 票")]
    [TestCase(LimitType.Value, "投票中，滿 100 In 幣截止，目前 20 In 幣、2 票")]
    public void FormatVoting_WhileOpen_ShowsClosingConditionWithoutResult(LimitType limit, string expectedStatus)
    {
        var voting = new Voting
        {
            Title = "往哪走",
            Policy = PolicyType.Equality,
            Limit = limit,
            DeadLine = limit == LimitType.Time ? new DateTime(2026, 12, 24, 18, 0, 0) : null,
            NumberLimit = 10,
            CoinLimit = 100
        };

        var markdown = MarkdownExportHelper.FormatVoting(new Converter(), voting, [new OptionTally(1, "往北走", 2, 20), new OptionTally(2, "往南走", 0, 0)]);

        Assert.That(GetLines(markdown)[1], Is.EqualTo(expectedStatus));
        Assert.That(markdown, Does.Not.Contain("被選中"));
    }

    [Test]
    public void FormatVoting_WithoutVotes_ShowsZeroPercent()
    {
        var voting = new Voting { Title = "往哪走", Policy = PolicyType.Equality, End = true };

        var markdown = MarkdownExportHelper.FormatVoting(new Converter(), voting, [new OptionTally(1, "往北走", 0, 0)]);

        Assert.That(markdown, Does.EndWith("- 往北走：0 票（0%）"));
    }

    /// <summary>
    /// 拆成一行一行，拿掉空白行
    /// </summary>
    /// <param name="markdown">Markdown</param>
    /// <returns>有內容的行</returns>
    private static List<string> GetLines(string markdown) =>
        markdown.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();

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
