using System.Threading.Tasks;

using Involver.Extensions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Extensions
{
    /// <summary>
    /// 全站轉址規則：www 轉到主網域、已搬移的頁面轉到新網址
    /// </summary>
    [TestFixture]
    public class InvolverRewriteExtensionsTests
    {
        [TestCase("/", "", "https://involver.tw/")]
        [TestCase("/Novels/Details", "?id=5", "https://involver.tw/Novels/Details?id=5")]
        public async Task CreateInvolverRewriteOptions_WhenHostIsWww_RedirectsPermanentlyToApexAsync(
            string path, string query, string expectedLocation)
        {
            var (context, nextCalled) = await RunAsync("www.involver.tw", path, query);

            Assert.That(nextCalled(), Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status308PermanentRedirect));
            Assert.That(context.Response.Headers.Location.ToString(), Is.EqualTo(expectedLocation));
        }

        [TestCase("involver.tw")]
        [TestCase("localhost:5001")]
        public async Task CreateInvolverRewriteOptions_WhenHostIsNotWww_PassesThroughAsync(string host)
        {
            var (context, nextCalled) = await RunAsync(host, "/Novels", "");

            Assert.That(nextCalled(), Is.True);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        }

        [Test]
        public async Task CreateInvolverRewriteOptions_WhenPageMoved_RedirectsPermanentlyAsync()
        {
            var (context, nextCalled) = await RunAsync("involver.tw", "/StatisticalData", "?page=2");

            Assert.That(nextCalled(), Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status301MovedPermanently));
            Assert.That(context.Response.Headers.Location.ToString(), Is.EqualTo("/Admin/Users?page=2"));
        }

        [TestCase("/Novels/Details", "?id=5", "/Novels/Details/5")]
        [TestCase("/Novels/Details/", "?id=5", "/Novels/Details/5")]
        [TestCase("/novels/details", "?ID=5", "/Novels/Details/5")]
        [TestCase("/Novels/Details", "?utm_source=line&id=5&pageIndex=2", "/Novels/Details/5?utm_source=line&pageIndex=2")]
        public async Task CreateInvolverRewriteOptions_WhenNovelIdIsInQuery_RedirectsToNovelPageAsync(string path, string query, string expectedLocation)
        {
            var (context, nextCalled) = await RunAsync("involver.tw", path, query);

            Assert.That(nextCalled(), Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status301MovedPermanently));
            Assert.That(context.Response.Headers.Location.ToString(), Is.EqualTo(expectedLocation));
        }

        // 新網址、沒有有效 ID 的網址，以及本來就用 ?id= 的其他詳情頁都不轉
        [TestCase("/Novels/Details/5", "")]
        [TestCase("/Novels/Details/5", "?id=6")]
        [TestCase("/Novels/Details", "")]
        [TestCase("/Novels/Details", "?id=")]
        [TestCase("/Novels/Details", "?id=-5")]
        [TestCase("/Novels/Details", "?id=5&id=6")]
        [TestCase("/Novels/Details", "?id=//evil.example")]
        [TestCase("/Novels/Details", "?id=99999999999")]
        [TestCase("/Episodes/Details", "?id=5")]
        [TestCase("/Articles/Details", "?id=5")]
        public async Task CreateInvolverRewriteOptions_WhenUrlIsNotLegacyNovelPage_PassesThroughAsync(string path, string query)
        {
            var (_, nextCalled) = await RunAsync("involver.tw", path, query);

            Assert.That(nextCalled(), Is.True);
        }

        [Test]
        public async Task CreateInvolverRewriteOptions_WhenLegacyNovelPageIsPosted_PassesThroughAsync()
        {
            var (_, nextCalled) = await RunAsync("involver.tw", "/Novels/Details", "?id=5", HttpMethods.Post);

            Assert.That(nextCalled(), Is.True);
        }

        /// <summary>
        /// 用全站轉址規則處理一個 https 請求
        /// </summary>
        /// <param name="host">請求的主機</param>
        /// <param name="path">請求的路徑</param>
        /// <param name="query">查詢字串（含 ?，沒有時為空字串）</param>
        /// <param name="method">HTTP 方法</param>
        /// <returns>處理後的 HttpContext，以及請求是否往下傳給下一個中介軟體</returns>
        private static async Task<(HttpContext Context, System.Func<bool> NextCalled)> RunAsync(
            string host, string path, string query, string method = "GET")
        {
            var nextCalled = false;
            var middleware = new RewriteMiddleware(
                _ =>
                {
                    nextCalled = true;
                    return Task.CompletedTask;
                },
                Substitute.For<IWebHostEnvironment>(),
                NullLoggerFactory.Instance,
                Options.Create(InvolverRewriteExtensions.CreateInvolverRewriteOptions()));

            var context = new DefaultHttpContext();
            context.Request.Method = method;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString(host);
            context.Request.Path = path;
            context.Request.QueryString = new QueryString(query);

            await middleware.Invoke(context);
            return (context, () => nextCalled);
        }
    }
}
