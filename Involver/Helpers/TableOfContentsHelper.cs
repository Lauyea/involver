using HtmlAgilityPack;

using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Html;

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Involver.Helpers
{
    /// <summary>
    /// 產生文章的目錄，並替內文的標題加上錨點
    /// </summary>
    public static class TableOfContentsHelper
    {
        /// <summary>
        /// 目錄最多幾個項目，之後的標題照常顯示，但不列進目錄、也沒有錨點。現有內容最多 52 個；
        /// 每個項目會在內文、桌面與手機的目錄各輸出一次，沒有上限時頁面可能膨脹到好幾 MB
        /// </summary>
        public const int MaxItems = 200;

        /// <summary>
        /// 消毒內文，替標題加上 id 與錨點連結，並產生目錄。
        /// id 由伺服器在消毒之後才加：<see cref="CustomHtmlSanitizer"/> 不保留內容裡的 id，順序反過來目錄就跳不到標題。
        /// </summary>
        /// <param name="htmlContent">還沒消毒的內文 HTML，可以是 null</param>
        /// <param name="processedHtml">消毒過、標題帶有 id 的內文，頁面直接輸出，不必再消毒</param>
        /// <returns>目錄項目，最多 <see cref="MaxItems"/> 個；沒有標題時是空的清單</returns>
        public static List<TocItem> Generate(string htmlContent, out IHtmlContent processedHtml)
        {
            var toc = new List<TocItem>();
            var sanitizedHtml = CustomHtmlSanitizer.SanitizeHtml(htmlContent);
            if (string.IsNullOrEmpty(sanitizedHtml))
            {
                processedHtml = HtmlString.Empty;
                return toc;
            }

            var doc = new HtmlDocument();
            doc.LoadHtml(sanitizedHtml);

            var headings = doc.DocumentNode.SelectNodes("//h1|//h2|//h3|//h4|//h5|//h6");
            if (headings == null)
            {
                processedHtml = new HtmlString(sanitizedHtml);
                return toc;
            }

            var usedIds = new HashSet<string>();

            // 同名標題下一個要試的編號：從上次的位置接著找，不必每次從 1 開始，大量同名標題時成本才和標題數成正比
            var nextSuffixes = new Dictionary<string, int>();

            foreach (var heading in headings)
            {
                if (toc.Count == MaxItems)
                {
                    break;
                }

                var text = heading.InnerText.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                // Create a URL-friendly ID
                var id = text.ToLower();
                // Replace whitespace with a hyphen
                id = Regex.Replace(id, @"\s+", "-");
                // Remove any character that is not a letter, number, or hyphen.
                // \p{L} matches any unicode letter. \p{N} matches any unicode number.
                id = Regex.Replace(id, @"[^\p{L}\p{N}-]", "");
                id = id.Length > 50 ? id.Substring(0, 50) : id;

                id = "h-" + id; // 避免 querySelector 無法抓到阿拉伯數字開頭的 id

                // Ensure ID is unique
                var originalId = id;
                var suffix = nextSuffixes.GetValueOrDefault(originalId, 1);
                while (!usedIds.Add(id))
                {
                    id = $"{originalId}-{suffix++}";
                }

                nextSuffixes[originalId] = suffix;

                // Update the heading
                heading.SetAttributeValue("id", id);
                var anchor = doc.CreateElement("a");
                anchor.SetAttributeValue("href", "#" + id);
                anchor.AddClass("anchor-link");
                anchor.InnerHtml = " #";
                heading.AppendChild(anchor);

                // Add to TOC
                toc.Add(new TocItem
                {
                    Id = id,
                    Text = text,
                    Level = int.Parse(heading.Name.Substring(1))
                });
            }

            processedHtml = new HtmlString(doc.DocumentNode.OuterHtml);
            return toc;
        }
    }
}
