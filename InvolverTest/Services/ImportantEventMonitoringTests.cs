using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

using DataAccess.Models.Monitoring;

using Involver.Common;
using Involver.Services.Monitoring;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #259：重要事件的判斷、logger、爬蟲路徑、壞掉的站內連結與 App Insights 連結
    /// </summary>
    [TestFixture]
    public class ImportantEventMonitoringTests
    {
        [TestCase(LogLevel.Error, 0, "Involver.Pages.Index", true)]
        [TestCase(LogLevel.Critical, 0, "Microsoft.AspNetCore.Server.Kestrel", true)]
        [TestCase(LogLevel.Warning, 1201, "Involver.Services.Recaptcha.RecaptchaVerifier", true)]
        [TestCase(LogLevel.Warning, 1003, "Microsoft.AspNetCore.Routing.EndpointMiddleware", false)]
        [TestCase(LogLevel.Warning, 0, "Involver.Pages.Index", false)]
        [TestCase(LogLevel.Warning, 42, "Involver.Pages.Index", false)]
        [TestCase(LogLevel.Information, 1230, "Involver.Areas.Identity.Pages.Account.LoginModel", false)]
        [TestCase(LogLevel.Error, 0, "Involver.Services.Monitoring.ImportantEventWriter", false)]
        [TestCase(LogLevel.Warning, 1501, "Involver.Services.Monitoring.BrokenLinkLoggingMiddleware", true)]
        public void ShouldCapture_LevelEventIdAndCategory_ReturnsExpected(LogLevel level, int eventId, string category, bool expected)
        {
            Assert.That(ImportantEventClassifier.ShouldCapture(level, new EventId(eventId), category), Is.EqualTo(expected));
        }

        [Test]
        public void Classify_OwnEventIdInRange_UsesEventIdCategory()
        {
            var category = ImportantEventClassifier.Classify(LogEventIds.EmailSendFailed, "Involver.Services.Email.EmailSender", null!);
            Assert.That(category, Is.EqualTo(ImportantEventCategory.Email));
        }

        [Test]
        public void Classify_FrameworkEventIdInRange_IgnoresEventIdRange()
        {
            var category = ImportantEventClassifier.Classify(new EventId(1001), "Microsoft.EntityFrameworkCore.Database.Command", null!);
            Assert.That(category, Is.EqualTo(ImportantEventCategory.Database));
        }

        [Test]
        public void GetDetail_ExceptionsThrownFromDifferentMethods_ReturnsDifferentDetails()
        {
            var first = ImportantEventFingerprint.GetDetail(ImportantEventCategory.UnhandledException, "/a", Capture(ThrowFromFirst));
            var second = ImportantEventFingerprint.GetDetail(ImportantEventCategory.UnhandledException, "/a", Capture(ThrowFromSecond));

            Assert.Multiple(() =>
            {
                Assert.That(first, Does.EndWith(nameof(ThrowFromFirst)));
                Assert.That(second, Does.EndWith(nameof(ThrowFromSecond)));
            });
        }

        [Test]
        public void GetDetail_BrokenLink_ReturnsPath()
        {
            Assert.That(ImportantEventFingerprint.GetDetail(ImportantEventCategory.BrokenLink, "/missing", null!), Is.EqualTo("/missing"));
        }

        /// <summary>
        /// 在這個方法丟出例外（丟出位置不同於 <see cref="ThrowFromSecond"/>）
        /// </summary>
        private static void ThrowFromFirst() => throw new InvalidOperationException("first");

        /// <summary>
        /// 在這個方法丟出例外（丟出位置不同於 <see cref="ThrowFromFirst"/>）
        /// </summary>
        private static void ThrowFromSecond() => throw new InvalidOperationException("second");

        /// <summary>
        /// 執行並取得丟出的例外（保留堆疊與丟出位置）
        /// </summary>
        /// <param name="action">會丟出例外的動作</param>
        /// <returns>丟出的例外</returns>
        private static Exception Capture(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                return ex;
            }

            throw new AssertionException("沒有丟出例外");
        }

        [Test]
        public void Classify_DatabaseExceptionWrapped_ReturnsDatabase()
        {
            var exception = new InvalidOperationException("outer", new DbUpdateException("db"));
            var category = ImportantEventClassifier.Classify(default, "Involver.Pages.Index", exception);
            Assert.That(category, Is.EqualTo(ImportantEventCategory.Database));
        }

        [Test]
        public void Classify_ExceptionHandlerMiddleware_ReturnsUnhandledException()
        {
            var category = ImportantEventClassifier.Classify(
                default, "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", new InvalidOperationException());
            Assert.That(category, Is.EqualTo(ImportantEventCategory.UnhandledException));
        }

        [Test]
        public void Classify_OtherError_ReturnsOther()
        {
            var category = ImportantEventClassifier.Classify(default, "Involver.Pages.Index", new InvalidOperationException());
            Assert.That(category, Is.EqualTo(ImportantEventCategory.Other));
        }

        [Test]
        public void Log_ErrorWithException_EnqueuesEntryWithRequestInfo()
        {
            var queue = new ImportantEventQueue();
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Path = "/Novels/Details";
            httpContext.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "user-1")], "test"));
            var provider = new ImportantEventLoggerProvider(queue, new HttpContextAccessor { HttpContext = httpContext });
            var logger = provider.CreateLogger("Involver.Pages.Novels.DetailsModel");

            logger.LogError(new TimeoutException("slow"), "Could not load novel {NovelId}", 7);

            Assert.That(queue.Reader.TryRead(out var entry), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(entry!.Message, Is.EqualTo("Could not load novel 7"));
                Assert.That(entry.ExceptionType, Is.EqualTo("System.TimeoutException"));
                Assert.That(entry.UserId, Is.EqualTo("user-1"));
                Assert.That(entry.RequestPath, Is.EqualTo("/Novels/Details"));
                Assert.That(entry.Category, Is.EqualTo(ImportantEventCategory.Other));
                Assert.That(entry.FingerprintDetail, Is.Null);
            });
        }

        [Test]
        public void Log_BrokenInternalLink_UsesPathAsFingerprintDetail()
        {
            var queue = new ImportantEventQueue();
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Path = "/images/missing.png";
            var provider = new ImportantEventLoggerProvider(queue, new HttpContextAccessor { HttpContext = httpContext });

            provider.CreateLogger("Involver.Services.Monitoring.BrokenLinkLoggingMiddleware").LogWarning(LogEventIds.BrokenInternalLink, "Broken internal link");
            Assert.That(queue.Reader.TryRead(out var entry), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(entry!.Category, Is.EqualTo(ImportantEventCategory.BrokenLink));
                Assert.That(entry.FingerprintDetail, Is.EqualTo("/images/missing.png"));
            });
        }

        [Test]
        public async Task Log_WhenSuppressed_DoesNotEnqueue()
        {
            var queue = new ImportantEventQueue();
            var logger = new ImportantEventLoggerProvider(queue, new HttpContextAccessor()).CreateLogger("Involver.Test");

            // AsyncLocal：在另一個非同步流程暫停，不影響這個測試流程
            await Task.Run(() =>
            {
                ImportantEventSuppression.Suppress();
                logger.LogError("inside writer");
            });
            Assert.That(queue.Reader.TryRead(out _), Is.False);

            logger.LogError("outside writer");
            Assert.That(queue.Reader.TryRead(out _), Is.True);
        }

        [TestCase("/wp-login.php", true)]
        [TestCase("/WP-ADMIN/setup-config.php", true)]
        [TestCase("/xmlrpc.php", true)]
        [TestCase("/.env", true)]
        [TestCase("/.git/config", true)]
        [TestCase("/index.php/home", true)]
        [TestCase("/backup.sql", true)]
        [TestCase("/", false)]
        [TestCase("/Admin/Events", false)]
        [TestCase("/Novels/Details", false)]
        [TestCase("/css/site.css", false)]
        public void IsScannerPath_Path_ReturnsExpected(string path, bool expected)
        {
            Assert.That(ScannerPaths.IsScannerPath(new PathString(path)), Is.EqualTo(expected));
        }

        [TestCase("/Env", true)]
        [TestCase("/_env", true)]
        [TestCase("/assets/env", true)]
        [TestCase("/config/env/production.js", true)]
        [TestCase("/env.backup", true)]
        [TestCase("/env.txt", true)]
        [TestCase("/product/.env.staging", true)]
        [TestCase("/appsettings.Production.json", true)]
        [TestCase("/backend/API/appsettings.json", true)]
        [TestCase("/root/.aws/credentials", true)]
        [TestCase("/.s3cfg", true)]
        [TestCase("/.mcp.json", true)]
        [TestCase("/phpinfo", true)]
        [TestCase("/config.json", true)]
        [TestCase("/aws.json", true)]
        [TestCase("/web.config", true)]
        [TestCase("/web.config.txt", true)]
        [TestCase("/backup/Web.Config.bak", true)]
        [TestCase("/elmah.axd", true)]
        [TestCase("/trace.axd", true)]
        [TestCase("/swagger/v1/swagger.json", true)]
        [TestCase("/openapi.json", true)]
        [TestCase("/.well-known/openid-configuration", true)]
        [TestCase("/assets/app-config.json", true)]
        [TestCase("/runtime-config.js", true)]
        [TestCase("/runtime-config.json", true)]
        [TestCase("/firebase-config.json", true)]
        [TestCase("/asset-manifest.json", true)]
        [TestCase("/manifest.json", true)]
        [TestCase("/ngsw.json", true)]
        [TestCase("/llms.txt", true)]
        [TestCase("/env-config.js", true)]
        [TestCase("/settings.json", true)]
        [TestCase("/assets/settings.json", true)]
        [TestCase("/package.json", true)]
        [TestCase("/build-manifest.json", true)]
        [TestCase("/mix-manifest.json", true)]
        [TestCase("/webpack-manifest.json", true)]
        [TestCase("/service-worker.js", true)]
        [TestCase("/sw.js", true)]
        [TestCase("/graphql", true)]
        [TestCase("/v3/api-docs", true)]
        [TestCase("/.well-known/apple-app-site-association", true)]
        [TestCase("/js/tools/judge-settings.js", false)]
        [TestCase("/favicon.png", false)]
        [TestCase("/webconfig", false)]
        [TestCase("/.well-known/assetlinks.json", false)]
        [TestCase("/Envelope", false)]
        [TestCase("/Tags/environment", false)]
        [TestCase("/js/site.d938oslv5e.js", false)]
        [TestCase("/wp-login.php", true)]
        [TestCase("/Novels/Details", false)]
        public void IsScannerOrSecretProbePath_Path_ReturnsExpected(string path, bool expected)
        {
            Assert.That(ScannerPaths.IsScannerOrSecretProbePath(new PathString(path)), Is.EqualTo(expected));
        }

        [TestCase("/Env")]
        [TestCase("/appsettings.Production.json")]
        [TestCase("/root/.aws/credentials")]
        [TestCase("/web.config.txt")]
        [TestCase("/trace.axd")]
        [TestCase("/swagger/v1/swagger.json")]
        public void IsScannerPath_SecretProbe_ReturnsFalse(string path)
        {
            // 秘密設定的試探要留在 Application Insights，萬一回 200 才查得到
            Assert.That(ScannerPaths.IsScannerPath(new PathString(path)), Is.False);
        }

        [TestCase("GET", "/Novels/Details", 404, "https://involver.tw/Novels", true)]
        [TestCase("GET", "/Novels/Details", 200, "https://involver.tw/Novels", false)]
        [TestCase("POST", "/Novels/Details", 404, "https://involver.tw/Novels", false)]
        [TestCase("GET", "/Novels/Details", 404, "https://www.google.com/", false)]
        [TestCase("GET", "/Novels/Details", 404, "", false)]
        [TestCase("GET", "/api/v1/comments/3", 404, "https://involver.tw/Novels", false)]
        [TestCase("GET", "/wp-login.php", 404, "https://involver.tw/", false)]
        [TestCase("GET", "/Nov", 404, "https://involver.tw/Novels", true)]
        [TestCase("GET", "/Novels/Details", 404, "https://involver.tw/Novels/Details/6", false)]
        [TestCase("GET", "/Follows/", 404, "https://involver.tw/Follows/Followers", false)]
        [TestCase("GET", "/.well-known/", 404, "https://involver.tw/.well-known/", false)]
        [TestCase("GET", "/null", 404, "https://involver.tw/Novels", false)]
        [TestCase("GET", "/Episodes/undefined", 404, "https://involver.tw/Episodes/Details?id=3", false)]
        [TestCase("GET", "/Novels/nullable", 404, "https://involver.tw/Novels", true)]
        [TestCase("GET", "/true", 404, "https://involver.tw/", false)]
        [TestCase("GET", "/Novels/Details/true", 404, "https://involver.tw/", false)]
        [TestCase("GET", "/Identity/Profile/false", 404, "https://involver.tw/", false)]
        [TestCase("GET", "/Novels/trueStory", 404, "https://involver.tw/Novels", true)]
        [TestCase("GET", "/Tags/奇幻", 404, "https://involver.tw/Tags/%E5%A5%87%E5%B9%BB/Novels", false)]
        public void IsBrokenInternalLink_Request_ReturnsExpected(string method, string path, int status, string referer, bool expected)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = method;
            context.Request.Path = path;
            context.Request.Host = new HostString("involver.tw");
            if (!string.IsNullOrEmpty(referer))
            {
                context.Request.Headers.Referer = referer;
            }

            var result = BrokenLinkLoggingMiddleware.IsBrokenInternalLink(context.Request, status, out var refererPath);

            Assert.That(result, Is.EqualTo(expected));
            if (expected)
            {
                Assert.That(refererPath, Is.EqualTo("/Novels"));
            }
        }

        [TestCase("/webfonts/fa-solid-900.woff2", null, false)]
        [TestCase("/webfonts/fa-brands-400.ttf", null, false)]
        [TestCase("/chart.js", null, false)]
        [TestCase("/ckeditor5/translations/zh.js", "document", false)]
        [TestCase("/css/missing.css", "", false)]
        [TestCase("/css/missing-export.css", "empty", true)]
        [TestCase("/env-config.js", "empty", false)]
        [TestCase("/service-worker.js", "serviceworker", false)]
        [TestCase("/js/missing.js", "script", true)]
        [TestCase("/js/tools/missing-worker.js", "worker", true)]
        [TestCase("/js/site.fo8bhc9vz4.js", "script", false)]
        [TestCase("/css/site.wrokrqyxvt.css", "style", false)]
        [TestCase("/lib/chart.js/dist/chart.x4hns5na1p.js", "script", false)]
        [TestCase("/css/missing.css", "style", true)]
        [TestCase("/webfonts/fa-solid-900.woff2", "font", true)]
        [TestCase("/js/site.d938oslv5e.js.map", "script", false)]
        [TestCase("/js/tools/timeline-core.js.map", "empty", false)]
        [TestCase("/lib/bootstrap/dist/css/bootstrap.css.map", null, false)]
        [TestCase("/Novels/sitemap", null, true)]
        [TestCase("/Novels/Details", null, true)]
        [TestCase("/Novels/Details", "document", true)]
        public void IsBrokenInternalLink_SubresourceFetchDest_ReturnsExpected(string path, string? fetchDest, bool expected)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = path;
            context.Request.Host = new HostString("involver.tw");
            context.Request.Headers.Referer = "https://involver.tw/Functions/BracketBuilder";
            if (fetchDest is not null)
            {
                context.Request.Headers["Sec-Fetch-Dest"] = fetchDest;
            }

            var result = BrokenLinkLoggingMiddleware.IsBrokenInternalLink(context.Request, StatusCodes.Status404NotFound, out _);

            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void BuildTraceLink_WithoutResourceIdOrTraceId_ReturnsNull()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AppInsightsLinkBuilder.BuildTraceLink(null!, "abcd", DateTime.UtcNow), Is.Null);
                Assert.That(AppInsightsLinkBuilder.BuildTraceLink("/subscriptions/x", null!, DateTime.UtcNow), Is.Null);
                Assert.That(AppInsightsLinkBuilder.BuildTraceLink("/subscriptions/x", "not-hex\"", DateTime.UtcNow), Is.Null);
            });
        }

        [Test]
        public void BuildTraceLink_WithResourceId_EmbedsCompressedQueryWithTraceId()
        {
            const string resourceId = "/subscriptions/sub/resourceGroups/rg/providers/microsoft.insights/components/involver";
            const string traceId = "0af7651916cd43dd8448eb211c80319c";

            var link = AppInsightsLinkBuilder.BuildTraceLink(resourceId, traceId, new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc));

            Assert.That(link, Does.StartWith("https://portal.azure.com/#blade/Microsoft_Azure_Monitoring_Logs/LogsBlade/resourceId/%2Fsubscriptions%2Fsub"));
            var encoded = Uri.UnescapeDataString(link!.Split("/q/")[1]);
            using var input = new GZipStream(new MemoryStream(Convert.FromBase64String(encoded)), CompressionMode.Decompress);
            using var reader = new StreamReader(input, Encoding.UTF8);
            var query = reader.ReadToEnd();
            Assert.Multiple(() =>
            {
                Assert.That(query, Does.Contain($"operation_Id == \"{traceId}\""));
                Assert.That(query, Does.Contain("datetime(2026-11-30T07:00:00Z) .. datetime(2026-11-30T09:00:00Z)"));
            });
        }

        [Test]
        public void GetOriginalPath_ReExecutedByExceptionHandler_ReturnsOriginalPath()
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Path = "/Error";
            httpContext.Features.Set<IExceptionHandlerPathFeature>(new ExceptionHandlerFeature
            {
                Error = new InvalidOperationException(),
                Path = "/Novels/Details/3",
            });

            Assert.That(ImportantEventLoggerProvider.GetOriginalPath(httpContext), Is.EqualTo("/Novels/Details/3"));
        }

        [Test]
        public void GetOriginalPath_NormalRequest_ReturnsRequestPath()
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Path = "/Novels/Details/3";

            Assert.That(ImportantEventLoggerProvider.GetOriginalPath(httpContext), Is.EqualTo("/Novels/Details/3"));
        }
    }
}
