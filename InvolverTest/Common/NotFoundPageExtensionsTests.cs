using System.IO;
using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 使用者打開不存在的網址時顯示 404 頁；API、頁面載入的資源與爬蟲維持只有狀態碼
    /// </summary>
    [TestFixture]
    public class NotFoundPageExtensionsTests
    {
        private const string PageBody = "not found page";

        [TestCase("GET", "/Nowhere", "document", true)]
        [TestCase("HEAD", "/Nowhere", "document", false)]
        [TestCase("POST", "/Nowhere", "document", false)]
        [TestCase("GET", "/Nowhere", "empty", false)]
        [TestCase("GET", "/Nowhere.png", "image", false)]
        [TestCase("GET", "/Nowhere", null, false)]
        [TestCase("GET", "/api/v1/nowhere", "document", false)]
        [TestCase("GET", "/wp-login.php", "document", false)]
        public async Task UseNotFoundPage_WithEmptyNotFound_RendersOnlyForBrowserNavigation(string method, string path, string? fetchDest, bool renders)
        {
            var context = CreateContext(method, path, fetchDest);

            await BuildPipeline(StatusCodes.Status404NotFound, body: null)(context);

            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(ReadBody(context), Is.EqualTo(renders ? PageBody : string.Empty));
            Assert.That(context.Request.Path.Value, Is.EqualTo(path));
        }

        [Test]
        public async Task UseNotFoundPage_WithExistingBody_KeepsBody()
        {
            var context = CreateContext("GET", "/Novels/Details", "document");

            await BuildPipeline(StatusCodes.Status404NotFound, "content not found")(context);

            Assert.That(ReadBody(context), Is.EqualTo("content not found"));
        }

        /// <summary>
        /// 建立只有 404 頁與一個固定回應的管線
        /// </summary>
        /// <param name="statusCode">404 頁以外的路徑回的狀態碼</param>
        /// <param name="body">404 頁以外的路徑回的內容；null 表示沒有內容</param>
        /// <returns>管線</returns>
        private static RequestDelegate BuildPipeline(int statusCode, string? body)
        {
            var app = new ApplicationBuilder(new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider());
            app.UseNotFoundPage();
            app.Run(async context =>
            {
                if (context.Request.Path == NotFoundPageExtensions.PagePath)
                {
                    await WriteAsync(context, PageBody);
                    return;
                }

                context.Response.StatusCode = statusCode;
                if (body is not null)
                {
                    await WriteAsync(context, body);
                }
            });
            return app.Build();
        }

        /// <summary>
        /// 寫入純文字內容
        /// </summary>
        /// <param name="context">目前的請求</param>
        /// <param name="body">內容</param>
        private static Task WriteAsync(HttpContext context, string body)
        {
            context.Response.ContentType = "text/plain";
            return context.Response.WriteAsync(body, context.RequestAborted);
        }

        /// <summary>
        /// 建立請求
        /// </summary>
        /// <param name="method">HTTP 方法</param>
        /// <param name="path">路徑</param>
        /// <param name="fetchDest"><c>Sec-Fetch-Dest</c> 標頭；null 表示沒有送</param>
        /// <returns>請求與可以讀回內容的回應</returns>
        private static DefaultHttpContext CreateContext(string method, string path, string? fetchDest)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = method;
            context.Request.Path = path;
            if (fetchDest is not null)
            {
                context.Request.Headers["Sec-Fetch-Dest"] = fetchDest;
            }

            context.Response.Body = new MemoryStream();
            return context;
        }

        /// <summary>
        /// 讀出回應的內容
        /// </summary>
        /// <param name="context">執行完的請求</param>
        /// <returns>內容</returns>
        private static string ReadBody(HttpContext context)
        {
            context.Response.Body.Position = 0;
            using var reader = new StreamReader(context.Response.Body);
            return reader.ReadToEnd();
        }
    }
}
