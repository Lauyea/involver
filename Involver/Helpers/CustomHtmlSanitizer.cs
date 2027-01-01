using System.Runtime.CompilerServices;

using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

using Ganss.Xss;

using HtmlAgilityPack;

using Involver.Extensions;

namespace Involver.Helpers
{
    /// <summary>
    /// 使用者內容的 HTML 消毒：以 HtmlSanitizer 的預設白名單為基礎，再依網站的需要收緊。
    /// </summary>
    public static class CustomHtmlSanitizer
    {
        /// <summary>
        /// 使用者內容可以使用的 class，其他的一律移除（區分大小寫）。系統骰標記另外處理，見 <see cref="KeepSystemDiceClass"/>。
        /// 編輯器新增會輸出 class 的外掛，或網站新增給內容用的樣式時，要加到這裡。
        /// </summary>
        private static readonly string[] AllowedContentClasses =
        [
            // CKEditor 的圖片、表格、嵌入影片
            "image",
            "image_resized",
            "image-style-align-center",
            "image-style-align-left",
            "image-style-align-right",
            "image-style-block-align-left",
            "image-style-block-align-right",
            "image-style-side",
            "media",
            "table",

            // CKEditor 的清單：整個項目套用粗體、顏色等格式時，項目符號跟著套用
            "ck-list-marker-bold",
            "ck-list-marker-color",
            "ck-list-marker-italic",

            // 「計算過程」段落（ckeditor-setup.js 的 CALC_NOTE_CLASS）
            "calc-note",

            // 舊內容手寫的 YouTube 嵌入（樣式在 _Layout.cshtml）
            "responsive-iframe",
            "video-container",

            // Markdown 轉換工具的表格，以及 ParseImage 加在圖片上的 class
            "img-fluid",
            "table-bordered",
            "table-sm",
        ];

        /// <summary>
        /// 表單類的標籤：使用者內容用不到。只拿掉標籤，裡面的文字保留（見 <see cref="FilterTags"/>）
        /// </summary>
        private static readonly string[] FormTags =
        [
            "button", "datalist", "fieldset", "form", "input", "keygen", "label", "legend",
            "optgroup", "option", "output", "select", "textarea",
        ];

        /// <summary>
        /// 只有表單會用到的屬性。value 與 type 不在這裡，編號清單（ol、li）也會用到
        /// </summary>
        private static readonly string[] FormAttributes =
        [
            "accept", "accept-charset", "action", "autocomplete", "autosave", "challenge", "checked", "disabled",
            "enctype", "for", "keytype", "list", "maxlength", "method", "multiple", "novalidate",
            "pattern", "placeholder", "prompt", "readonly", "required", "selected",
        ];

        /// <summary>
        /// 會讓內容離開原本的位置，或畫到自己的範圍之外的 CSS 屬性。
        /// 編輯器的輸出只有舊版的嵌入影片用到 position、top、left，版面由 site.css 的 figure.media 補回
        /// </summary>
        private static readonly string[] DisplacingCssProperties =
        [
            // 定位
            "position", "top", "right", "bottom", "left", "z-index",

            // 邊界（負值會往外移）
            "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",

            // 變形
            "transform", "transform-origin", "transform-style", "perspective", "perspective-origin", "backface-visibility",

            // 動畫（可以套用網站樣式裡的 keyframes）
            "animation", "animation-delay", "animation-direction", "animation-duration", "animation-fill-mode",
            "animation-iteration-count", "animation-name", "animation-play-state", "animation-timing-function",

            // 畫在元素外面
            "box-shadow", "outline", "outline-color", "outline-offset", "outline-style", "outline-width",
        ];

        /// <summary>
        /// 解析一份內容最多配置多少記憶體：固定的部分（位元組）
        /// </summary>
        private const long ParseBudgetBase = 16 * 1024 * 1024;

        /// <summary>
        /// 解析一份內容最多配置多少記憶體：每個輸入字元再加多少位元組。
        /// 一般段落約 50，最耗資源的一般內容（整篇都是一小段一小段的彩色文字）約 500
        /// </summary>
        private const long ParseBudgetPerChar = 1024;

        /// <summary>
        /// 解析後的內容最多是輸入的幾倍長（解析時會補上省略的標籤）。現有內容最大 2.44 倍，2,000 字以上的最大 1.25 倍
        /// </summary>
        private const int MaxExpansionRatio = 4;

        /// <summary>
        /// 解析後的長度上限再加上的固定字元數，避免很短的內容因為補了幾個標籤就超過倍數
        /// </summary>
        private const int ExpansionAllowance = 4096;

        /// <summary>
        /// 巢狀最多幾層，更深的標籤會攤平成同一層，文字不受影響。現有內容最深 6 層。
        /// 消毒後的 HTML 會再交給其他遞迴處理的程式（例如轉成 Markdown），層數有限才不會用完堆疊
        /// </summary>
        private const int MaxNestingDepth = 100;

        /// <summary>
        /// 全站共用的消毒器。設定好之後不再修改，SanitizeDom 可以同時從多個執行緒呼叫
        /// </summary>
        private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

        /// <summary>
        /// 消毒器預設的解析環境（包含處理 style 屬性的服務），自己解析時要沿用同一個
        /// </summary>
        private static readonly IBrowsingContext ParserContext = Sanitizer.HtmlParserFactory().ParseDocument(string.Empty).Context;

        /// <summary>
        /// 消毒使用者內容的 HTML：移除不允許的標籤、屬性、class 與樣式，並替圖片加上 img-fluid。
        /// id 一律移除，需要 id 的（例如目錄的錨點）由伺服器在消毒之後加上，見 <see cref="TableOfContentsHelper"/>。
        /// 結構太複雜、解析後會大量展開的內容不消毒，改成顯示跳脫後的原始文字：
        /// 顯示已存內容的頁面也會呼叫，不能丟例外；跳脫的成本和長度成正比，也不會遺失作者的內容。
        /// </summary>
        /// <param name="html">使用者內容的 HTML，可以是 null 或空字串</param>
        /// <returns>消毒後的 HTML；null 或空字串時原樣回傳</returns>
        public static string SanitizeHtml(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return html;
            }

            using var document = ParseWithinLimits(html);
            if (document == null)
            {
                return html.PlainTextToHtml(alwaysEncode: true);
            }

            Sanitizer.SanitizeDom(document);
            return ParseImage(document.Body.ChildNodes.ToHtml(Sanitizer.OutputFormatter));
        }

        /// <summary>
        /// 內容的結構是不是太複雜，<see cref="SanitizeHtml"/> 會退回純文字。存檔前用來提醒作者
        /// </summary>
        /// <param name="html">使用者內容的 HTML，可以是 null 或空字串</param>
        /// <returns>太複雜時為 true</returns>
        public static bool IsTooComplex(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return false;
            }

            using var document = ParseWithinLimits(html);
            return document == null;
        }

        /// <summary>
        /// 解析內容，並檢查解析的用量與展開後的長度
        /// </summary>
        /// <param name="html">使用者內容的 HTML</param>
        /// <returns>解析後的文件；超過任何一個上限時為 null</returns>
        private static IHtmlDocument ParseWithinLimits(string html)
        {
            var document = ParseWithinBudget(html);
            if (document != null && IsOverExpanded(document, (long)html.Length * MaxExpansionRatio + ExpansionAllowance))
            {
                document.Dispose();
                return null;
            }

            return document;
        }

        /// <summary>
        /// 解析內容，配置的記憶體超過預算或剩餘的堆疊不夠時就停止。
        /// 直接在消毒器使用的解析器上計量，不另外用其他解析器預先檢查：不同的解析器對同一段內容的判讀可能不同，會漏掉。
        /// </summary>
        /// <param name="html">使用者內容的 HTML</param>
        /// <returns>解析後的文件；中途停止時為 null</returns>
        private static IHtmlDocument ParseWithinBudget(string html)
        {
            // 解析是同步的，不會換執行緒，所以可以用目前執行緒的配置量計算
            var limit = GC.GetAllocatedBytesForCurrentThread() + ParseBudgetBase + html.Length * ParseBudgetPerChar;
            var options = Sanitizer.HtmlParserFactory().Options with
            {
                MaximumDepth = MaxNestingDepth,
                OnToken = (_, _) =>
                {
                    // 解析器遇到連續的 pre、listing 會遞迴，所以剩餘的堆疊不夠時也要停止
                    if (GC.GetAllocatedBytesForCurrentThread() > limit || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                    {
                        throw new ParseBudgetExceededException();
                    }
                },

                // iframe 的 srcdoc 會在解析時另外解析成一份文件，不受上面的預算限制；消毒後也不保留這個屬性，所以一開始就略過
                ShouldEmitAttribute = (ref _, name) => !name.Span.Equals("srcdoc", StringComparison.OrdinalIgnoreCase),
            };

            try
            {
                // 開頭和 HtmlSanitizer.Sanitize 一樣，內容才會照標準模式解析成 body 的內容
                return new HtmlParser(options, ParserContext).ParseDocument("<!doctype html><html><body>" + html);
            }
            catch (ParseBudgetExceededException)
            {
                return null;
            }
        }

        /// <summary>
        /// 判斷解析後的內容寫回 HTML 會不會超過上限。消毒與輸出的成本由這個長度決定，所以在消毒之前檢查
        /// </summary>
        /// <param name="document">解析後的文件</param>
        /// <param name="maxLength">長度上限</param>
        /// <returns>超過上限時為 true</returns>
        private static bool IsOverExpanded(IHtmlDocument document, long maxLength)
        {
            var length = 0L;
            var pending = new Stack<INode>();
            pending.Push(document.Body);

            while (pending.TryPop(out var node))
            {
                if (node is IElement element)
                {
                    // 開始與結束標籤：<p></p>；屬性：空格、名稱、等號、兩個引號、值
                    length += element.LocalName.Length * 2 + 5;
                    foreach (var attribute in element.Attributes)
                    {
                        length += attribute.Name.Length + attribute.Value.Length + 4;
                    }
                }
                else
                {
                    length += node.NodeValue?.Length ?? 0;
                }

                if (length > maxLength)
                {
                    return true;
                }

                foreach (var child in node.ChildNodes)
                {
                    pending.Push(child);
                }
            }

            return false;
        }

        /// <summary>
        /// 解析時配置的記憶體超過預算或剩餘的堆疊不夠，用來中斷解析
        /// </summary>
        private sealed class ParseBudgetExceededException : Exception;

        /// <summary>
        /// 建立消毒器並套用網站的白名單
        /// </summary>
        /// <returns>設定好的消毒器</returns>
        private static HtmlSanitizer CreateSanitizer()
        {
            var sanitizer = new HtmlSanitizer();

            sanitizer.AllowedTags.ExceptWith(FormTags);
            sanitizer.AllowedAttributes.ExceptWith(FormAttributes);
            sanitizer.AllowedAttributes.Add("class");
            sanitizer.AllowedClasses.UnionWith(AllowedContentClasses);
            sanitizer.AllowedCssProperties.ExceptWith(DisplacingCssProperties);

            sanitizer.RemovingTag += FilterTags;
            sanitizer.RemovingCssClass += KeepSystemDiceClass;

            return sanitizer;
        }

        /// <summary>
        /// 保留系統骰標記的 class，讓留言 API 接著用 <see cref="DiceHelper.RemoveSystemDiceMarkers"/> 移除不是網站擲的。
        /// 那邊不分大小寫，這裡也要一樣；先被拿掉 class 的話，那邊就認不出來了。
        /// </summary>
        /// <param name="sender">HtmlSanitizer</param>
        /// <param name="e">要移除的 class</param>
        private static void KeepSystemDiceClass(object sender, RemovingCssClassEventArgs e)
        {
            if (DiceHelper.SystemDiceClasses.Contains(e.CssClass, StringComparer.OrdinalIgnoreCase))
            {
                e.Cancel = true;
            }
        }

        /// <summary>
        /// 允許嵌入的 iframe 主機（必須完全相同，不比對前綴）
        /// </summary>
        private static readonly HashSet<string> IframeAllowedHosts = new(StringComparer.OrdinalIgnoreCase)
        {
            "www.youtube.com",
        };

        /// <summary>
        /// 保留指向允許主機的 https iframe；表單類的標籤只拿掉標籤，內容移到原本的位置；其餘照預設連同內容移除。
        /// </summary>
        /// <param name="sender">HtmlSanitizer</param>
        /// <param name="e">要移除的標籤</param>
        private static void FilterTags(object sender, RemovingTagEventArgs e)
        {
            if (FormTags.Contains(e.Tag.LocalName))
            {
                // 移出來的內容還在文件裡，消毒器接著照樣檢查
                e.Tag.Before([.. e.Tag.ChildNodes]);
                return;
            }

            if (e.Tag.TagName.Equals("iframe", StringComparison.OrdinalIgnoreCase)
                && IsAllowedIframeSource(e.Tag.GetAttribute("src")))
            {
                e.Cancel = true;
            }
        }

        /// <summary>
        /// 判斷 iframe 的 src 是否為允許的來源：要能解析成絕對網址、使用 https，而且主機完全符合白名單。
        /// 用字串前綴比對會讓 https://www.youtube.com.evil.example 之類的網址通過。
        /// </summary>
        /// <param name="src">iframe 的 src 屬性，可能為 null</param>
        /// <returns>允許時為 true</returns>
        private static bool IsAllowedIframeSource(string src)
        {
            return Uri.TryCreate(src, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && IframeAllowedHosts.Contains(uri.Host);
        }

        private static string ParseImage(string pHtml)
        {
            // 大部分的內容沒有圖片，不必為了找圖片再解析一次
            if (!pHtml.Contains("<img", StringComparison.OrdinalIgnoreCase))
            {
                return pHtml;
            }

            HtmlDocument doc = new HtmlDocument();
            doc.LoadHtml(pHtml);
            var imgs = doc.DocumentNode.SelectNodes("//img");

            if (imgs != null)
            {
                foreach (var item in imgs)
                {
                    item.SetAttributeValue("class", "img-fluid");
                }
                using (StringWriter tw = new StringWriter())
                {
                    doc.Save(tw);
                    return tw.ToString();
                }
            }
            else
            {
                return pHtml;
            }
        }
    }
}