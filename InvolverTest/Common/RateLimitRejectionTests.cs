using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="RateLimitRejection"/> 的測試
/// </summary>
[TestFixture]
public class RateLimitRejectionTests
{
    [Test]
    public void BuildMessage_WhenRetryAfterUnknown_ReturnsGenericMessage()
    {
        Assert.That(RateLimitRejection.BuildMessage(null), Is.EqualTo("操作太頻繁，請稍後再試。"));
    }

    [Test]
    public void BuildMessage_WhenUnderOneMinute_ReturnsSeconds()
    {
        Assert.That(RateLimitRejection.BuildMessage(TimeSpan.FromSeconds(12.3)), Is.EqualTo("操作太頻繁，最晚 13 秒後可以再試。"));
    }

    [Test]
    public void BuildMessage_WhenOneMinuteOrMore_ReturnsMinutes()
    {
        Assert.That(RateLimitRejection.BuildMessage(TimeSpan.FromSeconds(301)), Is.EqualTo("操作太頻繁，最晚 6 分鐘後可以再試。"));
    }

    [TestCase(119, "操作太頻繁，最晚 119 分鐘後可以再試。")]
    [TestCase(120, "操作太頻繁，最晚 2 小時後可以再試。")]
    [TestCase(1440, "操作太頻繁，最晚 24 小時後可以再試。")]
    public void BuildMessage_WhenTwoHoursOrMore_ReturnsHours(int minutes, string expected)
    {
        Assert.That(RateLimitRejection.BuildMessage(TimeSpan.FromMinutes(minutes)), Is.EqualTo(expected));
    }

    [Test]
    public async Task OnRejectedAsync_WhenLimiterHasRetryAfter_SetsRetryAfterHeader()
    {
        var (httpContext, _) = CreateContext("203.0.113.5", "/Novels");
        var context = await CreateRejectedContextAsync(httpContext);

        await RateLimitRejection.OnRejectedAsync(context, CancellationToken.None);

        Assert.That(int.Parse(httpContext.Response.Headers.RetryAfter.ToString()), Is.InRange(1, 60));
    }

    [Test]
    public async Task OnRejectedAsync_WhenPagePath_WritesTextMessage()
    {
        var (httpContext, _) = CreateContext("203.0.113.5", "/Novels");
        var context = await CreateRejectedContextAsync(httpContext);

        await RateLimitRejection.OnRejectedAsync(context, CancellationToken.None);

        Assert.That(httpContext.Response.ContentType, Is.EqualTo("text/plain; charset=utf-8"));
    }

    [Test]
    public async Task OnRejectedAsync_WhenApiPath_WritesJsonError()
    {
        var (httpContext, _) = CreateContext("203.0.113.5", "/api/v1/comments");
        using var body = new MemoryStream();
        httpContext.Response.Body = body;
        var context = await CreateRejectedContextAsync(httpContext);

        await RateLimitRejection.OnRejectedAsync(context, CancellationToken.None);

        using var json = JsonDocument.Parse(body.ToArray());
        Assert.That(json.RootElement.GetProperty("error").GetString(), Does.StartWith("操作太頻繁"));
    }

    [Test]
    public async Task OnRejectedAsync_WhenSameIpRejectedTwice_LogsOnce()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var services = CreateServices(logger);

        foreach (var path in new[] { "/Novels", "/Articles" })
        {
            var (httpContext, _) = CreateContext("203.0.113.5", path, services);
            await RateLimitRejection.OnRejectedAsync(await CreateRejectedContextAsync(httpContext), CancellationToken.None);
        }

        Assert.That(CountWarnings(logger), Is.EqualTo(1));
    }

    [Test]
    public async Task OnRejectedAsync_WhenDifferentIps_LogsEach()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var services = CreateServices(logger);

        foreach (var ip in new[] { "203.0.113.5", "203.0.113.6" })
        {
            var (httpContext, _) = CreateContext(ip, "/Novels", services);
            await RateLimitRejection.OnRejectedAsync(await CreateRejectedContextAsync(httpContext), CancellationToken.None);
        }

        Assert.That(CountWarnings(logger), Is.EqualTo(2));
    }

    [Test]
    public async Task OnRejectedAsync_WhenScannerPath_DoesNotLog()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var (httpContext, _) = CreateContext("203.0.113.5", "/notify/.env", CreateServices(logger));

        await RateLimitRejection.OnRejectedAsync(await CreateRejectedContextAsync(httpContext), CancellationToken.None);

        Assert.That(CountWarnings(logger), Is.Zero);
    }

    [Test]
    public async Task OnRejectedAsync_WhenScannerPathThenPagePath_LogsPagePath()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var services = CreateServices(logger);

        foreach (var path in new[] { "/wp-login.php", "/Novels" })
        {
            var (httpContext, _) = CreateContext("203.0.113.5", path, services);
            await RateLimitRejection.OnRejectedAsync(await CreateRejectedContextAsync(httpContext), CancellationToken.None);
        }

        Assert.That(CountWarnings(logger), Is.EqualTo(1));
    }

    /// <summary>
    /// 計算 logger 收到幾次 Warning
    /// </summary>
    /// <param name="logger">替身 logger</param>
    /// <returns>次數</returns>
    private static int CountWarnings(ILogger logger)
    {
        return logger.ReceivedCalls()
            .Count(call => call.GetMethodInfo().Name == nameof(ILogger.Log) && call.GetArguments()[0] is LogLevel.Warning);
    }

    /// <summary>
    /// 建立有記憶體快取與指定 logger 的服務容器
    /// </summary>
    /// <param name="logger">logger；null 時用不輸出的 logger</param>
    /// <returns>服務容器</returns>
    private static ServiceProvider CreateServices(ILogger? logger = null)
    {
        var loggerFactory = Substitute.For<ILoggerFactory>();
        loggerFactory.CreateLogger(Arg.Any<string>()).Returns(logger ?? Substitute.For<ILogger>());

        return new ServiceCollection()
            .AddMemoryCache()
            .AddSingleton(loggerFactory)
            .BuildServiceProvider();
    }

    /// <summary>
    /// 建立指定 IP 與路徑的請求
    /// </summary>
    /// <param name="ip">IP</param>
    /// <param name="path">路徑</param>
    /// <param name="services">服務容器；null 時建立新的</param>
    /// <returns>請求與服務容器</returns>
    private static (DefaultHttpContext HttpContext, IServiceProvider Services) CreateContext(string ip, string path, IServiceProvider? services = null)
    {
        services ??= CreateServices();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        httpContext.Request.Path = path;
        httpContext.Request.Method = HttpMethods.Get;
        return (httpContext, services);
    }

    /// <summary>
    /// 用上限 1 的固定時間窗限流器取得一個被拒絕的 lease
    /// </summary>
    /// <param name="httpContext">請求</param>
    /// <returns>被拒絕的 context</returns>
    private static async Task<OnRejectedContext> CreateRejectedContextAsync(HttpContext httpContext)
    {
        var limiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 1,
            QueueLimit = 0,
            Window = TimeSpan.FromMinutes(1)
        });
        using var granted = await limiter.AcquireAsync();
        var rejected = await limiter.AcquireAsync();

        return new OnRejectedContext { HttpContext = httpContext, Lease = rejected };
    }
}
