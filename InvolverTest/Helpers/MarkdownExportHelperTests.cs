using System.Linq;

using Involver.Helpers;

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
}
