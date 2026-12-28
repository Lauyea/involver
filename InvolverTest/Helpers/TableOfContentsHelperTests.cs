using System.IO;
using System.Linq;
using System.Text.Encodings.Web;

using Involver.Helpers;

using Microsoft.AspNetCore.Html;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    /// <summary>
    /// <see cref="TableOfContentsHelper"/> 的測試：目錄的 id 由伺服器決定，內文輸出前已經消毒
    /// </summary>
    [TestFixture]
    public class TableOfContentsHelperTests
    {
        [TestCase(null)]
        [TestCase("")]
        public void Generate_WhenContentIsNullOrEmpty_ReturnsEmptyTocAndContent(string? html)
        {
            var toc = TableOfContentsHelper.Generate(html!, out var processedHtml);

            Assert.That(toc, Is.Empty);
            Assert.That(ToHtml(processedHtml), Is.Empty);
        }

        [Test]
        public void Generate_WithHeadings_AddsIdsMatchingToc()
        {
            var toc = TableOfContentsHelper.Generate("<h2>第一章 開始</h2><p>內文</p><h3>第一章 開始</h3>", out var processedHtml);

            var html = ToHtml(processedHtml);
            Assert.That(toc.Select(t => t.Id), Is.EqualTo(new[] { "h-第一章-開始", "h-第一章-開始-1" }));
            Assert.That(toc.Select(t => t.Level), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(html, Does.Contain("<h2 id=\"h-第一章-開始\">"));
            Assert.That(html, Does.Contain("<h3 id=\"h-第一章-開始-1\">"));
            Assert.That(html, Does.Contain("href=\"#h-第一章-開始\""));
        }

        [Test]
        public void Generate_WithIdsInContent_KeepsOnlyServerGeneratedIds()
        {
            TableOfContentsHelper.Generate("<h2 id=\"a\">標題</h2><p id=\"b\">內文</p>", out var processedHtml);

            var html = ToHtml(processedHtml);
            Assert.That(html, Does.Contain("<h2 id=\"h-標題\">"));
            Assert.That(html, Does.Contain("<p>內文</p>"));
        }

        [TestCase("<h2>標題</h2><p onclick=\"a()\">內文</p><script>a()</script>")]
        [TestCase("<p onclick=\"a()\">內文</p><script>a()</script>")]
        public void Generate_WithDisallowedHtml_ReturnsSanitizedContent(string content)
        {
            TableOfContentsHelper.Generate(content, out var processedHtml);

            var html = ToHtml(processedHtml);
            Assert.That(html, Does.EndWith("<p>內文</p>"));
        }

        /// <summary>
        /// 取得頁面實際輸出的 HTML
        /// </summary>
        /// <param name="content">要輸出的內容</param>
        /// <returns>HTML 字串</returns>
        private static string ToHtml(IHtmlContent content)
        {
            using var writer = new StringWriter();
            content.WriteTo(writer, HtmlEncoder.Default);
            return writer.ToString();
        }
    }
}
