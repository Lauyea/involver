using Involver.Pages.Functions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NUnit.Framework;

namespace InvolverTest.Pages.Functions
{
    /// <summary>
    /// Markdown 轉 HTML 工具頁（/Functions/MarkdownToHtml）的測試：長度上限與解析失敗時的錯誤訊息
    /// </summary>
    [TestFixture]
    public class MarkdownToHtmlModelTests
    {
        /// <summary>
        /// 建立帶有 ModelState 的頁面模型
        /// </summary>
        /// <param name="markdown">使用者輸入的 Markdown</param>
        /// <returns>頁面模型</returns>
        private static MarkdownToHtmlModel CreateModel(string? markdown)
        {
            var actionContext = new ActionContext(
                new DefaultHttpContext(),
                new RouteData(),
                new PageActionDescriptor(),
                new ModelStateDictionary());
            return new MarkdownToHtmlModel
            {
                MarkdownContent = markdown!,
                PageContext = new PageContext(actionContext),
            };
        }

        /// <summary>
        /// 取得 MarkdownContent 欄位的錯誤訊息
        /// </summary>
        /// <param name="model">頁面模型</param>
        /// <returns>錯誤訊息，沒有錯誤時為 null</returns>
        private static string? GetContentError(MarkdownToHtmlModel model)
        {
            return model.ModelState.TryGetValue(nameof(MarkdownToHtmlModel.MarkdownContent), out var entry)
                && entry.Errors.Count > 0
                ? entry.Errors[0].ErrorMessage
                : null;
        }

        [Test]
        public void OnGet_Always_RendersSampleWithBootstrapTable()
        {
            var model = CreateModel(null);

            model.OnGet();

            Assert.That(model.MarkdownContent, Is.Not.Empty);
            Assert.That(model.HtmlContent, Does.Contain("<table class=\"table table-bordered table-sm\">"));
        }

        [Test]
        public void OnPost_WithNormalMarkdown_RendersHtmlWithLinksAndTables()
        {
            var model = CreateModel("[Involver](https://involver.tw)\n\n| A | B |\n| - | - |\n| 1 | 2 |\n\n+---+---+\n| C | D |\n+---+---+\n");

            model.OnPost();

            Assert.That(GetContentError(model), Is.Null);
            Assert.That(model.HtmlContent, Does.Contain("<a href=\"https://involver.tw\">Involver</a>"));
            Assert.That(model.HtmlContent, Does.Contain("<table class=\"table table-bordered table-sm\">"));
            Assert.That(model.HtmlContent, Does.Contain("<td>C</td>"));
        }

        [Test]
        public void OnPost_WithNullContent_ReturnsEmptyHtml()
        {
            var model = CreateModel(null);

            model.OnPost();

            Assert.That(GetContentError(model), Is.Null);
            Assert.That(model.HtmlContent, Is.Empty);
        }

        [Test]
        public void OnPost_AtMaxLength_Converts()
        {
            var model = CreateModel(new string('a', MarkdownToHtmlModel.MaxMarkdownLength));

            model.OnPost();

            Assert.That(GetContentError(model), Is.Null);
            Assert.That(model.HtmlContent, Does.StartWith("<p>a"));
        }

        [Test]
        public void OnPost_OverMaxLength_AddsErrorWithoutConverting()
        {
            var model = CreateModel(new string('a', MarkdownToHtmlModel.MaxMarkdownLength + 1));

            model.OnPost();

            Assert.That(GetContentError(model), Is.EqualTo(MarkdownToHtmlModel.TooLongMessage));
            Assert.That(model.HtmlContent, Is.Empty);
        }

        [Test]
        public void OnPost_NestingTooDeep_AddsTooComplexError()
        {
            // 超過 Markdig 的巢狀深度上限（128 層）時，Markdig 會丟 ArgumentException
            var model = CreateModel(new string('>', 300) + " a");

            model.OnPost();

            Assert.That(GetContentError(model), Is.EqualTo(MarkdownToHtmlModel.TooComplexMessage));
            Assert.That(model.HtmlContent, Is.Empty);
        }

        [Test]
        public void TryConvertToHtml_NestingTooDeep_ReturnsFalse()
        {
            var success = MarkdownToHtmlModel.TryConvertToHtml(new string('>', 300) + " a", out var html);

            Assert.That(success, Is.False);
            Assert.That(html, Is.Empty);
        }
    }
}
