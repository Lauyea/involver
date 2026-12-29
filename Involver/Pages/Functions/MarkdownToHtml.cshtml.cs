using Involver.Common;

using Markdig;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Involver.Pages.Functions
{
    /// <summary>
    /// Markdown 轉 HTML 的工具頁（匿名可用），輸入有長度上限，避免單一請求佔用伺服器太久
    /// </summary>
    [AllowBannedMember("唯讀的工具，不儲存內容")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.ToolSubmit)]
    public class MarkdownToHtmlModel : PageModel
    {
        /// <summary>
        /// Markdown 輸入最多的字元數。Markdig 解析的時間會隨長度超過線性成長，
        /// 正式環境是單核主機，所以上限只留給一般的一篇文章或一章的長度。
        /// </summary>
        public const int MaxMarkdownLength = 20_000;

        /// <summary>超過長度上限時的錯誤訊息</summary>
        public static readonly string TooLongMessage = $"Markdown 最多 {MaxMarkdownLength:N0} 個字元，請分段轉換。";

        /// <summary>巢狀太深、Markdig 無法解析時的錯誤訊息</summary>
        public const string TooComplexMessage = "Markdown 的格式太複雜（巢狀太深或表格太大），無法轉換。請減少巢狀的清單、引言、連結與強調符號，或把表格分成幾個。";

        /// <summary>打開頁面時的範例內容</summary>
        private const string SampleMarkdown = "# Hello, Markdown!\n\nThis is a sample text.\n\n| Header 1 | Header 2 |\n| -------- | -------- |\n| Cell 1   | Cell 2   |\n| Cell 3   | Cell 4   |\n\n- Item 1\n- Item 2";

        /// <summary>
        /// 轉換用的 pipeline（支援 pipe 與 grid 表格）。MarkdownPipeline 建好之後可以跨執行緒重用，不必每次請求都 Build。
        /// </summary>
        private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
            .UsePipeTables()
            .UseGridTables()
            .Build();

        /// <summary>使用者輸入的 Markdown</summary>
        [BindProperty]
        public string MarkdownContent { get; set; }

        /// <summary>轉換後的 HTML；輸入超過上限或無法解析時為空字串</summary>
        public string HtmlContent { get; set; } = string.Empty;

        /// <summary>
        /// 顯示範例內容與轉換結果
        /// </summary>
        public void OnGet()
        {
            MarkdownContent = SampleMarkdown;
            TryConvertToHtml(MarkdownContent, out var html);
            HtmlContent = html;
        }

        /// <summary>
        /// 轉換使用者輸入的 Markdown。超過長度上限時不解析；格式太複雜而解析失敗時顯示錯誤
        /// </summary>
        public void OnPost()
        {
            var markdown = MarkdownContent ?? string.Empty;
            if (markdown.Length > MaxMarkdownLength)
            {
                ModelState.AddModelError(nameof(MarkdownContent), TooLongMessage);
                return;
            }

            if (!TryConvertToHtml(markdown, out var html))
            {
                ModelState.AddModelError(nameof(MarkdownContent), TooComplexMessage);
                return;
            }

            HtmlContent = html;
        }

        /// <summary>
        /// 用 Markdig 把 Markdown 轉成 HTML，表格加上 Bootstrap 的樣式。
        /// 巢狀超過 Markdig 的深度上限時，Markdig 會丟 ArgumentException，這裡接住並回傳 false。
        /// </summary>
        /// <param name="markdown">要轉換的 Markdown；長度由呼叫端先檢查</param>
        /// <param name="html">轉換後的 HTML；失敗時為空字串</param>
        /// <returns>轉換成功時為 true</returns>
        public static bool TryConvertToHtml(string markdown, out string html)
        {
            try
            {
                html = Markdown.ToHtml(markdown ?? string.Empty, Pipeline)
                    .Replace("<table>", "<table class=\"table table-bordered table-sm\">");
                return true;
            }
            catch (ArgumentException)
            {
                html = string.Empty;
                return false;
            }
        }
    }
}
