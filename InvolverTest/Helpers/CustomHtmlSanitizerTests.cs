using System.Diagnostics;
using System.Linq;
using System.Text;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    /// <summary>
    /// <see cref="CustomHtmlSanitizer"/> 的測試：確認允許的標籤與 YouTube iframe 會保留，
    /// 危險的標籤與屬性會被移除。升級 HtmlSanitizer 時用來確認消毒結果沒有改變。
    /// </summary>
    [TestFixture]
    public class CustomHtmlSanitizerTests
    {
        [TestCase(null)]
        [TestCase("")]
        public void SanitizeHtml_WhenInputIsNullOrEmpty_ReturnsInput(string? html)
        {
            var result = CustomHtmlSanitizer.SanitizeHtml(html!);

            Assert.That(result, Is.EqualTo(html));
        }

        [Test]
        public void SanitizeHtml_WithAllowedTags_KeepsTagsAndAttributes()
        {
            const string html = "<p class=\"calc-note\">Hello <strong>world</strong> "
                + "<a href=\"https://involver.tw/Novels\">link</a><br></p>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Contain("<p class=\"calc-note\">"));
            Assert.That(result, Does.Contain("<strong>world</strong>"));
            Assert.That(result, Does.Contain("<a href=\"https://involver.tw/Novels\">link</a>"));
            Assert.That(result, Does.Contain("<br>"));
        }

        [Test]
        public void SanitizeHtml_WithYouTubeIframe_KeepsIframe()
        {
            const string html = "<iframe src=\"https://www.youtube.com/embed/dQw4w9WgXcQ\" width=\"560\" height=\"315\"></iframe>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Contain("<iframe"));
            Assert.That(result, Does.Contain("src=\"https://www.youtube.com/embed/dQw4w9WgXcQ\""));
        }

        [Test]
        public void SanitizeHtml_WithNonYouTubeIframe_RemovesIframe()
        {
            const string html = "<p>text</p><iframe src=\"https://evil.example.com/embed\"></iframe>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("<iframe"));
            Assert.That(result, Does.Contain("<p>text</p>"));
        }

        [TestCase("https://www.youtube.com.evil.example/embed/x")]
        [TestCase("https://www.youtube.com@evil.example/embed/x")]
        [TestCase("http://www.youtube.com/embed/x")]
        [TestCase("//www.youtube.com/embed/x")]
        [TestCase("javascript:alert(1)")]
        public void SanitizeHtml_WithLookalikeYouTubeIframe_RemovesIframe(string src)
        {
            var html = $"<p>text</p><iframe src=\"{src}\"></iframe>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("<iframe"));
            Assert.That(result, Does.Contain("<p>text</p>"));
        }

        [Test]
        public void SanitizeHtml_WithIframeWithoutSrc_RemovesIframeWithoutThrowing()
        {
            const string html = "<p>text</p><iframe width=\"560\"></iframe>";

            string result = null!;
            Assert.DoesNotThrow(() => result = CustomHtmlSanitizer.SanitizeHtml(html));

            Assert.That(result, Does.Not.Contain("<iframe"));
            Assert.That(result, Does.Contain("<p>text</p>"));
        }

        [Test]
        public void SanitizeHtml_WithScriptTag_RemovesScript()
        {
            const string html = "<p>safe</p><script>alert('xss')</script>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("<script"));
            Assert.That(result, Does.Not.Contain("alert"));
            Assert.That(result, Does.Contain("<p>safe</p>"));
        }

        [Test]
        public void SanitizeHtml_WithEventHandlerAttribute_RemovesAttribute()
        {
            const string html = "<a href=\"https://involver.tw\" onclick=\"alert('xss')\">link</a>"
                + "<img src=\"https://involver.tw/a.png\" onerror=\"alert('xss')\">";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("onclick"));
            Assert.That(result, Does.Not.Contain("onerror"));
            Assert.That(result, Does.Contain("<a href=\"https://involver.tw\">link</a>"));
        }

        [Test]
        public void SanitizeHtml_WithJavaScriptUrl_RemovesHref()
        {
            const string html = "<a href=\"javascript:alert('xss')\">link</a>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("javascript:"));
        }

        [Test]
        public void SanitizeHtml_WithImage_AddsImgFluidClass()
        {
            const string html = "<img src=\"https://involver.tw/a.png\" alt=\"cover\">";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Contain("src=\"https://involver.tw/a.png\""));
            Assert.That(result, Does.Contain("class=\"img-fluid\""));
        }

        [Test]
        public void SanitizeHtml_WithNamedImage_RemovesNameAttribute()
        {
            // HtmlSanitizer 11 起預設移除 img、iframe 等元素的 name，避免 DOM clobbering（例如蓋掉 document.getElementById）
            const string html = "<img name=\"getElementById\" src=\"https://involver.tw/a.png\">";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("name="));
            Assert.That(result, Does.Contain("src=\"https://involver.tw/a.png\""));
        }

        [Test]
        public void SanitizeHtml_WithContentEditable_RemovesAttribute()
        {
            // HtmlSanitizer 11 起預設不允許 contenteditable
            const string html = "<div contenteditable=\"true\">text</div>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Not.Contain("contenteditable"));
            Assert.That(result, Does.Contain("<div>text</div>"));
        }

        [TestCase("<div id=\"section\">text</div>")]
        [TestCase("<div ID=section>text</div>")]
        [TestCase("<div id=\"&#115;ection\">text</div>")]
        public void SanitizeHtml_WithIdAttribute_RemovesId(string html)
        {
            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo("<div>text</div>"));
        }

        [Test]
        public void SanitizeHtml_WithDataAttribute_RemovesAttribute()
        {
            // 前端元件用 data 屬性找自己的根元素，使用者內容不能帶
            const string html = "<div data-voting-app data-preview-app=\"\">text</div>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo("<div>text</div>"));
        }

        [Test]
        public void SanitizeHtml_WithFormElements_RemovesTagsAndKeepsText()
        {
            const string html = "<form action=\"https://example.com\" method=\"post\"><fieldset><legend>標題</legend>"
                + "<label for=\"a\">說明</label><input name=\"a\"><select><option>選項</option></select>"
                + "<textarea>段落</textarea><button formaction=\"https://example.com\">按鈕</button></fieldset></form><p>結尾</p>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo("標題說明選項段落按鈕<p>結尾</p>"));
        }

        [Test]
        public void SanitizeHtml_WithDisallowedContentInsideForm_StillSanitizesContent()
        {
            const string html = "<form><form></form><p id=\"a\" class=\"calc-note fixed-top\" onclick=\"a()\">text</p>"
                + "<script>a()</script><iframe src=\"https://example.com\"></iframe></form>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo("<p class=\"calc-note\">text</p>"));
        }

        [Test]
        public void SanitizeHtml_WithHtmlInsideTextarea_KeepsItAsText()
        {
            const string html = "<textarea><b onclick=\"a()\">text</b></textarea>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.StartWith("&lt;b"));
            Assert.That(result, Does.Not.Contain("<"));
        }

        [TestCase("position-fixed")]
        [TestCase("vh-100 fixed-top")]
        [TestCase("Calc-Note")]
        public void SanitizeHtml_WithClassNotInAllowList_RemovesClass(string cssClass)
        {
            var result = CustomHtmlSanitizer.SanitizeHtml($"<p class=\"{cssClass}\">text</p>");

            Assert.That(result, Is.EqualTo("<p>text</p>"));
        }

        [Test]
        public void SanitizeHtml_WithMixedClasses_KeepsOnlyAllowedClasses()
        {
            var result = CustomHtmlSanitizer.SanitizeHtml("<figure class=\"image fixed-top image-style-side\">text</figure>");

            Assert.That(result, Is.EqualTo("<figure class=\"image image-style-side\">text</figure>"));
        }

        [TestCase("calc-note")]
        [TestCase("dice-inline")]
        [TestCase("dice-roll-info")]
        [TestCase("Dice-Roll-Info")]
        [TestCase("image image_resized")]
        [TestCase("media")]
        [TestCase("table")]
        [TestCase("table table-bordered table-sm")]
        [TestCase("video-container")]
        public void SanitizeHtml_WithAllowedClass_KeepsClass(string cssClass)
        {
            var html = $"<div class=\"{cssClass}\">text</div>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo(html));
        }

        [TestCase("position: fixed; top: 0; left: 0; z-index: 9999")]
        [TestCase("inset: 0")]
        [TestCase("margin: -100px 0 0 -100px")]
        [TestCase("margin-top: calc(1px - 100px)")]
        [TestCase("transform: translate(100px, 100px)")]
        [TestCase("animation: progress-bar-stripes 1s infinite")]
        [TestCase("box-shadow: 0 0 0 100px red")]
        [TestCase("outline: 100px solid red")]
        public void SanitizeHtml_WithDisplacingStyle_RemovesStyle(string style)
        {
            var result = CustomHtmlSanitizer.SanitizeHtml($"<div style=\"{style}\">text</div>");

            Assert.That(result, Is.EqualTo("<div>text</div>"));
        }

        [Test]
        public void SanitizeHtml_WithEditorStyles_KeepsStyles()
        {
            const string html = "<p style=\"text-align: center; color: red; background-color: blue\">text</p>"
                + "<figure class=\"image image_resized\" style=\"width: 50%\">text</figure>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Contain("text-align: center"));
            Assert.That(result, Does.Contain("; color: "));
            Assert.That(result, Does.Contain("background-color: "));
            Assert.That(result, Does.Contain("style=\"width: 50%\""));
        }

        [Test]
        public void SanitizeHtml_WithEditorMediaEmbed_KeepsStructureForSiteStyles()
        {
            // site.css 的 figure.media 依這個結構補回嵌入影片的版面
            const string html = "<figure class=\"media\"><div data-oembed-url=\"https://www.youtube.com/watch?v=x\">"
                + "<div style=\"position: relative; padding-bottom: 56.2493%; height: 0;\">"
                + "<iframe src=\"https://www.youtube.com/embed/x\" style=\"position: absolute; width: 100%; height: 100%; top: 0; left: 0;\" allowfullscreen=\"\"></iframe>"
                + "</div></div></figure>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.StartWith("<figure class=\"media\"><div><div style=\"padding-bottom: 56.2493%; height: 0\"><iframe "));
            Assert.That(result, Does.Contain("style=\"width: 100%; height: 100%\""));
        }

        [Test]
        public void SanitizeHtml_WithNumberedListAttributes_KeepsAttributes()
        {
            const string html = "<ol start=\"3\" type=\"a\"><li value=\"5\">text</li></ol>";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo(html));
        }

        [TestCase(2_000)]
        [TestCase(8_000)]
        [TestCase(65_536)]
        public void SanitizeHtml_WithComplexStructure_ReturnsEncodedTextWithinLimits(int length)
        {
            var html = CreateComplexHtml(length);
            var stopwatch = Stopwatch.StartNew();

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            // 時間抓得很寬，只確認成本沒有隨長度平方成長；CI 的機器比較慢
            Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(10));
            Assert.That(result, Has.Length.LessThan(html.Length * 6 + 100));
            Assert.That(result, Does.StartWith("<p>&lt;p&gt;&lt;b "));
            Assert.That(result, Does.Not.Contain("<b"));
        }

        [Test]
        public void SanitizeHtml_WithLongRepeatedAttributes_ReturnsEncodedText()
        {
            // 元素不多，但每個都帶著很長的屬性，展開後一樣很長
            var html = $"<p><b title=\"{new string('a', 5_000)}\">" + string.Concat(Enumerable.Repeat("<p>x", 500));

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.StartWith("<p>&lt;p&gt;"));
            Assert.That(result, Has.Length.LessThan(html.Length * 6 + 100));
        }

        [TestCase("<pre>", 1_000)]
        [TestCase("<pre>", 13_000)]
        [TestCase("<listing>", 7_000)]
        public void SanitizeHtml_WithManyConsecutiveTags_KeepsText(string tag, int count)
        {
            var html = string.Concat(Enumerable.Repeat(tag, count)) + "內文";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Does.Contain("內文"));
            Assert.That(result, Has.Length.LessThan(html.Length * 6 + 100));
        }

        [TestCase("<div>")]
        [TestCase("<pre></a>")]
        public void SanitizeHtml_WithDeepNesting_LimitsDepthAndKeepsText(string fragment)
        {
            var html = string.Concat(Enumerable.Repeat(fragment, 2_000)) + "內文";

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            var openingTag = fragment[..(fragment.IndexOf('>') + 1)];
            Assert.That(result, Does.Contain("內文"));
            Assert.That(result, Does.Not.Contain(string.Concat(Enumerable.Repeat(openingTag, 101))));
        }

        [TestCase(null, false)]
        [TestCase("", false)]
        [TestCase("<p>一般<strong>內容</strong></p>", false)]
        [TestCase("純文字 a < b", false)]
        public void IsTooComplex_WithOrdinaryContent_ReturnsFalse(string? html, bool expected)
        {
            Assert.That(CustomHtmlSanitizer.IsTooComplex(html!), Is.EqualTo(expected));
        }

        [Test]
        public void IsTooComplex_WithComplexStructure_ReturnsTrue()
        {
            Assert.That(CustomHtmlSanitizer.IsTooComplex(CreateComplexHtml(8_000)), Is.True);
        }

        [TestCase("srcdoc")]
        [TestCase("SrcDoc")]
        public void SanitizeHtml_WithNestedDocumentAttribute_DoesNotParseIt(string attribute)
        {
            var html = $"<p>text</p><iframe src=\"https://www.youtube.com/embed/x\" {attribute}=\"{CreateComplexHtml(8_000)}\"></iframe>";
            var before = System.GC.GetAllocatedBytesForCurrentThread();

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(50_000_000));
            Assert.That(result, Is.EqualTo("<p>text</p><iframe src=\"https://www.youtube.com/embed/x\"></iframe>"));
        }

        [Test]
        public void SanitizeHtml_WithEncodedFallback_IsStableWhenSanitizedAgain()
        {
            // 評論存檔與顯示時各消毒一次，第二次不能再改變內容
            var once = CustomHtmlSanitizer.SanitizeHtml(CreateComplexHtml(8_000));

            var twice = CustomHtmlSanitizer.SanitizeHtml(once);

            Assert.That(System.Net.WebUtility.HtmlDecode(twice), Is.EqualTo(System.Net.WebUtility.HtmlDecode(once)));
            Assert.That(twice, Does.StartWith("<p>&lt;p&gt;"));
        }

        [TestCase("<p>這是一段文字，<strong>粗體</strong>結尾。</p>")]
        [TestCase("<p><span style=\"color: rgba(255, 0, 0, 1)\">字</span></p>")]
        [TestCase("<ul><li><a href=\"https://involver.tw\">連結</a></li></ul>")]
        [TestCase("<table><tbody><tr><td>一</td><td>二</td></tr></tbody></table>")]
        public void SanitizeHtml_WithLongOrdinaryContent_KeepsContent(string fragment)
        {
            var html = string.Concat(Enumerable.Repeat(fragment, 65_536 / fragment.Length));

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo(html));
        }

        [Test]
        public void SanitizeHtml_WithOmittedEndTags_KeepsTags()
        {
            // 省略結尾標籤是合法的 HTML，補上標籤後會變長，不能當成太複雜
            var html = string.Concat(Enumerable.Repeat("<p>x", 2_000));

            var result = CustomHtmlSanitizer.SanitizeHtml(html);

            Assert.That(result, Is.EqualTo(string.Concat(Enumerable.Repeat("<p>x</p>", 2_000))));
        }

        /// <summary>
        /// 產生指定長度、解析後會大量展開的內容
        /// </summary>
        /// <param name="length">大約的長度</param>
        /// <returns>HTML</returns>
        private static string CreateComplexHtml(int length)
        {
            var html = new StringBuilder("<p>");
            for (var i = 0; html.Length < length / 2; i++)
            {
                html.Append($"<b id={i}>");
            }

            while (html.Length < length)
            {
                html.Append("<p>x");
            }

            return html.ToString();
        }
    }
}
