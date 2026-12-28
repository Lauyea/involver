using System;
using System.Diagnostics;
using System.Linq;

using Involver.Extensions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Extensions
{
    [TestFixture]
    public class StringExtensionsTests
    {


        [SetUp]
        public void SetUp()
        {

        }

        [Test]
        public void ToMd5_StateUnderTest_ExpectedBehavior()
        {
            // Arrange
            string s = "lauyea@gmail.com";

            // Act
            var result = StringExtensions.ToMd5(
                s);

            // Assert
            Assert.That("aaa0890957be5148be6b9066461cf9b4" == result);
        }

        [Test]
        public void ToMd5_StateUnderTest_ExpectedBehavior2()
        {
            // Arrange
            string s = "yanrei@gmail.com";

            // Act
            var result = StringExtensions.ToMd5(
                s);

            // Assert
            Assert.That("312112d06c5f78cb50ca55a1bbe5bb60" == result);
        }

        [TestCase("<p>一二三四五六七八九十</p>", 20, "一二三四五六七八九十")]
        [TestCase("<p><strong>粗體</strong>文字很長很長很長很長很長很長很長很長</p>", 6, "粗體文字很長...")]
        [TestCase("<p>第一段</p><p>第二段</p>", 20, "第一段 第二段")]
        [TestCase("<p>A &amp; B&nbsp;C</p>", 20, "A & B C")]
        [TestCase("<figure class=\"image\"><img src=\"x.png\"></figure><p>內文</p>", 20, "內文")]
        [TestCase("<style>.a{}</style><script>alert(1)</script><p>安全</p>", 20, "安全")]
        [TestCase(null, 20, "")]
        [TestCase("", 20, "")]
        public void ToPlainTextPreview_WithHtml_ReturnsTruncatedPlainText(string html, int maxLength, string expected)
        {
            var result = html.ToPlainTextPreview(maxLength);

            Assert.That(result, Is.EqualTo(expected));
        }

        [TestCase("第一行<br>第二行", "第一行 第二行")]
        [TestCase("<table><tr><td>一</td><td>二</td></tr></table>", "一 二")]
        [TestCase("<ul><li>一<li>二</ul>", "一 二")]
        [TestCase("粗<b>體</b>字", "粗體字")]
        [TestCase("  前後 \r\n 空白  ", "前後 空白")]
        [TestCase("a < b & c", "a < b & c")]
        [TestCase("&lt;b&gt;", "<b>")]
        [TestCase("&#x1F600;", "😀")]
        [TestCase("<!-- 註解 -->內文", "內文")]
        [TestCase("<script>if (a < b) { x('</p>'); }</script>內文", "內文")]
        [TestCase("內文<script>沒有結尾", "內文")]
        public void ToPlainTextPreview_WithVariousMarkup_ReturnsReadableText(string html, string expected)
        {
            Assert.That(html.ToPlainTextPreview(100), Is.EqualTo(expected));
        }

        [TestCase("一二三", 3, "一二三")]
        [TestCase("一二三</p> ", 3, "一二三")]
        [TestCase("一二三<p>四", 3, "一二三...")]
        [TestCase("一二三<p>四", 4, "一二三 ...")]
        public void ToPlainTextPreview_NearMaxLength_AddsEllipsisOnlyWhenTruncated(string html, int maxLength, string expected)
        {
            Assert.That(html.ToPlainTextPreview(maxLength), Is.EqualTo(expected));
        }

        [TestCase("<div>")]
        [TestCase("<b title=\"a\"><p>")]
        [TestCase("<!--")]
        [TestCase("<")]
        public void ToPlainTextPreview_WithLongRepeatedMarkup_CompletesQuickly(string fragment)
        {
            var html = "開頭" + string.Concat(Enumerable.Repeat(fragment, 65_536 / fragment.Length));
            var stopwatch = Stopwatch.StartNew();

            var result = html.ToPlainTextPreview(int.MaxValue);

            // 時間抓得很寬，只確認成本和長度成正比；CI 的機器比較慢
            Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(5));
            Assert.That(result, Does.StartWith("開頭"));
        }

        [TestCase("<p>一<b>二</b></p>三 &amp;", "一二三 &amp;")]
        [TestCase("a < b", "a < b")]
        [TestCase("<a\n>b", "<a\n>b")]
        [TestCase("<a<b>c", "c")]
        public void StripHTML_WithMarkup_RemovesTagsOnly(string html, string expected)
        {
            Assert.That(html.StripHTML(), Is.EqualTo(expected));
        }

        [Test]
        public void StripHTML_WithLongUnclosedMarkup_CompletesQuickly()
        {
            var html = new string('<', 65_536);
            var stopwatch = Stopwatch.StartNew();

            var result = html.StripHTML();

            Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(5));
            Assert.That(result, Is.EqualTo(html));
        }

        [Test]
        public void ToPlainTextPreview_WhenCutInsideLongTag_DoesNotLeakMarkup()
        {
            var html = "<p><a href=\"https://example.com/a/very/long/url\">連結</a>之後的文字</p>";

            var result = html.ToPlainTextPreview(4);

            Assert.That(result, Is.EqualTo("連結之後..."));
            Assert.That(result, Does.Not.Contain("<"));
        }

        [Test]
        public void ToPlainTextPreview_WhenCutInsideSurrogatePair_DoesNotSplitIt()
        {
            var html = "<p>ab😀cd</p>";

            var result = html.ToPlainTextPreview(3);

            Assert.That(result, Is.EqualTo("ab..."));
        }

        [TestCase(null, 3, null)]
        [TestCase("", 3, "")]
        [TestCase("abc", 3, "abc")]
        [TestCase("abcd", 3, "abc")]
        [TestCase("ab😀", 4, "ab😀")]
        [TestCase("ab😀", 3, "ab")]
        [TestCase("😀", 1, "")]
        public void TruncateTo_WithMaxLength_KeepsWholeCharacters(string? text, int maxLength, string? expected)
        {
            Assert.That(text!.TruncateTo(maxLength), Is.EqualTo(expected));
        }

        [TestCase("第一行\r\n第二行", "<p>第一行<br>第二行</p>")]
        [TestCase("第一行\n第二行", "<p>第一行<br>第二行</p>")]
        [TestCase("a < b & c", "<p>a &lt; b &amp; c</p>")]
        [TestCase("<p>已經是 HTML</p>", "<p>已經是 HTML</p>")]
        [TestCase("", "")]
        public void PlainTextToHtml_WithInput_ReturnsEditorHtml(string text, string expected)
        {
            var result = text.PlainTextToHtml();

            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void PlainTextToHtml_WithAlwaysEncode_EscapesHtmlTags()
        {
            var result = "<b>不是粗體</b>".PlainTextToHtml(alwaysEncode: true);

            Assert.That(result, Is.EqualTo("<p>&lt;b&gt;不是粗體&lt;/b&gt;</p>"));
        }
    }
}