using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 頁面 404 時顯示說明；API 與 ?handler= 載入的片段維持只有狀態碼
    /// </summary>
    [TestFixture]
    public class ContentNotFoundPageFilterTests
    {
        [TestCase(true, "GET", "", true)]
        [TestCase(true, "GET", "?id=1", true)]
        [TestCase(true, "GET", "?id=1&handler=LoadMore", false)]
        [TestCase(true, "POST", "", false)]
        [TestCase(false, "GET", "", false)]
        public async Task OnResultExecutionAsync_WithNotFound_RendersViewOnlyForPages(bool isPage, string method, string query, bool renders)
        {
            var context = CreateContext(isPage, method, query, new NotFoundResult());

            await new ContentNotFoundPageFilter().OnResultExecutionAsync(context, () => Task.FromResult<ResultExecutedContext>(null!));

            Assert.That(context.Result is ViewResult, Is.EqualTo(renders));
            Assert.That((context.Result as ViewResult)?.StatusCode, Is.EqualTo(renders ? StatusCodes.Status404NotFound : null));
        }

        [Test]
        public async Task OnResultExecutionAsync_WithPageResult_KeepsResult()
        {
            var context = CreateContext(isPage: true, "GET", string.Empty, new PageResult());

            await new ContentNotFoundPageFilter().OnResultExecutionAsync(context, () => Task.FromResult<ResultExecutedContext>(null!));

            Assert.That(context.Result, Is.InstanceOf<PageResult>());
        }

        /// <summary>
        /// 建立 filter 的執行內容
        /// </summary>
        /// <param name="isPage">是 Razor Page 還是 API</param>
        /// <param name="method">HTTP 方法</param>
        /// <param name="query">查詢字串</param>
        /// <param name="result">handler 的結果</param>
        /// <returns>執行內容</returns>
        private static ResultExecutingContext CreateContext(bool isPage, string method, string query, IActionResult result)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Method = method;
            httpContext.Request.QueryString = new QueryString(query);
            ActionDescriptor descriptor = isPage ? new PageActionDescriptor() : new ControllerActionDescriptor();
            return new ResultExecutingContext(new ActionContext(httpContext, new RouteData(), descriptor), [], result, new object());
        }
    }
}
