using System.Net;
using System.Threading.Tasks;

using Involver.Extensions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NUnit.Framework;

namespace InvolverTest.Extensions
{
    /// <summary>
    /// 轉送標頭設定的測試
    /// </summary>
    [TestFixture]
    public class InvolverForwardedHeadersExtensionsTests
    {
        /// <summary>
        /// 容器收到 http、前端標示原本是 https 時，網站要當成 https；IP 取 Azure 前端加上的那一筆
        /// </summary>
        [Test]
        public async Task ConfigureInvolverForwardedHeaders_BehindAzureFrontEnd_UsesOriginalSchemeAndIp()
        {
            var request = await ApplyAsync("203.0.113.7:51234", "https");

            Assert.That(request.IsHttps, Is.True);
            Assert.That(request.HttpContext.Connection.RemoteIpAddress, Is.EqualTo(IPAddress.Parse("203.0.113.7")));
        }

        /// <summary>
        /// 使用者自己加的標頭在前面，只採用最右邊 Azure 前端加上的那一筆
        /// </summary>
        [Test]
        public async Task ConfigureInvolverForwardedHeaders_WhenClientSpoofsHeaders_UsesLastEntry()
        {
            var request = await ApplyAsync("198.51.100.1, 203.0.113.7", "http, https");

            Assert.That(request.IsHttps, Is.True);
            Assert.That(request.HttpContext.Connection.RemoteIpAddress, Is.EqualTo(IPAddress.Parse("203.0.113.7")));
        }

        /// <summary>
        /// 沒有轉送標頭時（平台直接呼叫容器）維持原本的 scheme
        /// </summary>
        [Test]
        public async Task ConfigureInvolverForwardedHeaders_WithoutHeaders_KeepsScheme()
        {
            var request = await ApplyAsync(null, null);

            Assert.That(request.Scheme, Is.EqualTo("http"));
        }

        /// <summary>
        /// 用網站的設定執行轉送標頭的 middleware；容器收到的請求一律是 http
        /// </summary>
        /// <param name="forwardedFor">X-Forwarded-For；null 時兩個標頭都不帶</param>
        /// <param name="forwardedProto">X-Forwarded-Proto</param>
        /// <returns>處理後的請求</returns>
        private static async Task<HttpRequest> ApplyAsync(string? forwardedFor, string? forwardedProto)
        {
            var services = new ServiceCollection();
            services.ConfigureInvolverForwardedHeaders();
            await using var provider = services.BuildServiceProvider();

            var context = new DefaultHttpContext();
            context.Request.Scheme = "http";
            context.Connection.RemoteIpAddress = IPAddress.Parse("169.254.130.1");
            if (forwardedFor != null)
            {
                context.Request.Headers["X-Forwarded-For"] = forwardedFor;
                context.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
            }

            var middleware = new ForwardedHeadersMiddleware(
                _ => Task.CompletedTask,
                NullLoggerFactory.Instance,
                provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>());
            await middleware.Invoke(context);
            return context.Request;
        }
    }
}