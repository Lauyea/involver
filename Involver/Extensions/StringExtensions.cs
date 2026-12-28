using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using HtmlAgilityPack;

namespace Involver.Extensions
{
    public static class StringExtensions
    {
        public static string ToMd5(this string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;

            var loweredBytes = Encoding.Default.GetBytes(s.ToLower());

            using var md5 = MD5.Create();

            var buffer = md5.ComputeHash(loweredBytes);

            var sb = new StringBuilder(buffer.Length * 2);

            for (var i = 0; i < buffer.Length; i++)
            {
                sb.Append(buffer[i].ToString("X2"));
            }

            return sb.ToString().ToLower();
        }

        public static string StripHTML(this string s)
        {
            return Regex.Replace(s, "<.*?>", String.Empty);
        }

        /// <summary>
        /// 將 HTML 內容轉成純文字預覽：先解析 HTML 取出文字、解碼實體並合併空白，再依長度截斷。
        /// 先去除標籤再截字，避免截在標籤中間造成破損的 HTML。
        /// </summary>
        /// <param name="html">原始 HTML 內容</param>
        /// <param name="maxLength">預覽最多保留的字元數</param>
        /// <returns>純文字預覽；超過長度時結尾加上「...」</returns>
        public static string ToPlainTextPreview(this string html, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return string.Empty;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            // script、style 的內容不是給讀者看的文字
            foreach (var node in doc.DocumentNode.SelectNodes("//script|//style") ?? Enumerable.Empty<HtmlNode>())
            {
                node.Remove();
            }

            // 區塊與換行元素前後補空白，避免不同段落的字黏在一起
            var sb = new StringBuilder();
            AppendText(doc.DocumentNode, sb);

            var text = Regex.Replace(HtmlEntity.DeEntitize(sb.ToString()), @"\s+", " ").Trim();

            if (text.Length <= maxLength)
            {
                return text;
            }

            return text.TruncateTo(maxLength) + "...";
        }

        /// <summary>
        /// 截斷到指定的字數，不會把 surrogate pair（如 emoji）切成一半：切到一半的字串不是有效的 Unicode，之後正規化會丟例外
        /// </summary>
        /// <param name="text">文字</param>
        /// <param name="maxLength">最多的字數</param>
        /// <returns>截斷後的文字；沒有超過或 null 時傳回原值</returns>
        public static string TruncateTo(this string text, int maxLength)
        {
            if (text == null || text.Length <= maxLength)
            {
                return text;
            }

            var cut = maxLength;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }

            return text[..cut];
        }

        /// <summary>
        /// 偵測字串裡是否有 HTML 標籤的規則（標籤名稱以英文字母或 / 開頭，排除「a &lt; b」這類文字）
        /// </summary>
        private static readonly Regex HtmlTagRegex = new(@"<[a-zA-Z/!][^>]*>", RegexOptions.Compiled);

        /// <summary>
        /// 把舊的純文字內容轉成 CKEditor 可以載入的 HTML：跳脫特殊字元並把換行轉成 &lt;br&gt;，整段包在 &lt;p&gt; 裡。
        /// 已經是 HTML 的內容原樣傳回，避免重複跳脫。
        /// </summary>
        /// <param name="text">純文字或 HTML 內容</param>
        /// <param name="alwaysEncode">一律當成純文字跳脫，不判斷是不是 HTML（例如簡單輸入框送出的留言，使用者打的標籤要原樣顯示）</param>
        /// <returns>可以放進 CKEditor 的 HTML；空字串或 null 時傳回原值</returns>
        public static string PlainTextToHtml(this string text, bool alwaysEncode = false)
        {
            if (string.IsNullOrWhiteSpace(text) || (!alwaysEncode && HtmlTagRegex.IsMatch(text)))
            {
                return text;
            }

            // WebUtility 只跳脫 < > & " '，中文維持原樣，不會因為編碼讓長度暴增
            var encoded = System.Net.WebUtility.HtmlEncode(text.Trim());
            return $"<p>{Regex.Replace(encoded, @"\r\n|\r|\n", "<br>")}</p>";
        }

        private static readonly HashSet<string> _blockTags =
        [
            "p", "div", "br", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6",
            "blockquote", "pre", "tr", "td", "th", "table", "figure", "figcaption", "hr", "section", "article"
        ];

        private static void AppendText(HtmlNode node, StringBuilder sb)
        {
            if (node.NodeType == HtmlNodeType.Text)
            {
                sb.Append(((HtmlTextNode)node).Text);
                return;
            }

            if (node.NodeType == HtmlNodeType.Comment)
            {
                return;
            }

            var isBlock = _blockTags.Contains(node.Name);
            if (isBlock)
            {
                sb.Append(' ');
            }

            foreach (var child in node.ChildNodes)
            {
                AppendText(child, sb);
            }

            if (isBlock)
            {
                sb.Append(' ');
            }
        }
    }
}