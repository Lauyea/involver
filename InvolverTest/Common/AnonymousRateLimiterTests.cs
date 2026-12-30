using System;
using System.Net;
using System.Security.Claims;

using Involver.Common;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="AnonymousRateLimiter"/> 的測試
/// </summary>
[TestFixture]
public class AnonymousRateLimiterTests
{
    [Test]
    public void GetAnonymousPartitionKey_WhenAnonymous_ReturnsClientIp()
    {
        var httpContext = CreateContext("203.0.113.5", authenticated: false);

        var key = AnonymousRateLimiter.GetAnonymousPartitionKey(httpContext);

        Assert.That(key, Is.EqualTo("203.0.113.5"));
    }

    [Test]
    public void GetAnonymousPartitionKey_WhenAuthenticated_ReturnsNull()
    {
        var httpContext = CreateContext("203.0.113.5", authenticated: true);

        var key = AnonymousRateLimiter.GetAnonymousPartitionKey(httpContext);

        Assert.That(key, Is.Null);
    }

    [Test]
    public void GetAnonymousPartitionKey_WhenIpMissing_ReturnsUnknown()
    {
        var httpContext = CreateContext(null, authenticated: false);

        var key = AnonymousRateLimiter.GetAnonymousPartitionKey(httpContext);

        Assert.That(key, Is.EqualTo("unknown"));
    }

    [Test]
    public void Create_WhenAnonymousExceedsLimit_RejectsRequest()
    {
        using var limiter = AnonymousRateLimiter.Create(2);
        var httpContext = CreateContext("203.0.113.5", authenticated: false);

        using var first = limiter.AttemptAcquire(httpContext);
        using var second = limiter.AttemptAcquire(httpContext);
        using var third = limiter.AttemptAcquire(httpContext);

        Assert.Multiple(() =>
        {
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(second.IsAcquired, Is.True);
            Assert.That(third.IsAcquired, Is.False);
        });
    }

    [Test]
    public void Create_WhenDifferentIps_CountsSeparately()
    {
        using var limiter = AnonymousRateLimiter.Create(1);

        using var first = limiter.AttemptAcquire(CreateContext("203.0.113.5", authenticated: false));
        using var other = limiter.AttemptAcquire(CreateContext("203.0.113.6", authenticated: false));

        Assert.Multiple(() =>
        {
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(other.IsAcquired, Is.True);
        });
    }

    [Test]
    public void Create_WhenAuthenticated_NeverRejects()
    {
        using var limiter = AnonymousRateLimiter.Create(1);
        var httpContext = CreateContext("203.0.113.5", authenticated: true);

        for (var i = 0; i < 10; i++)
        {
            using var lease = limiter.AttemptAcquire(httpContext);
            Assert.That(lease.IsAcquired, Is.True, $"第 {i + 1} 次請求");
        }
    }

    [Test]
    public void Create_WhenReExecutedForNotFoundPage_DoesNotCountAgain()
    {
        using var limiter = AnonymousRateLimiter.Create(1);
        var httpContext = CreateContext("203.0.113.5", authenticated: false);

        using var original = limiter.AttemptAcquire(httpContext);
        httpContext.Features.Set<IStatusCodeReExecuteFeature>(new StatusCodeReExecuteFeature());
        using var reExecuted = limiter.AttemptAcquire(httpContext);

        // 404 頁處理完，middleware 會移除 feature；下一個請求照常計數
        httpContext.Features.Set<IStatusCodeReExecuteFeature>(null);
        using var next = limiter.AttemptAcquire(httpContext);

        Assert.Multiple(() =>
        {
            Assert.That(original.IsAcquired, Is.True);
            Assert.That(reExecuted.IsAcquired, Is.True);
            Assert.That(next.IsAcquired, Is.False);
        });
    }

    [Test]
    public void Create_WhenReExecutedForErrorPage_DoesNotCountAgain()
    {
        using var limiter = AnonymousRateLimiter.Create(1);
        var httpContext = CreateContext("203.0.113.5", authenticated: false);

        using var original = limiter.AttemptAcquire(httpContext);
        httpContext.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = new InvalidOperationException() });
        using var reExecuted = limiter.AttemptAcquire(httpContext);

        Assert.Multiple(() =>
        {
            Assert.That(original.IsAcquired, Is.True);
            Assert.That(reExecuted.IsAcquired, Is.True);
        });
    }

    [Test]
    public void Create_WhenLimitIsZero_NeverRejects()
    {
        using var limiter = AnonymousRateLimiter.Create(0);
        var httpContext = CreateContext("203.0.113.5", authenticated: false);

        for (var i = 0; i < 10; i++)
        {
            using var lease = limiter.AttemptAcquire(httpContext);
            Assert.That(lease.IsAcquired, Is.True, $"第 {i + 1} 次請求");
        }
    }

    [Test]
    public void GetClientKey_WhenIpv6_ReturnsSlash64Prefix()
    {
        var first = CreateContext("2001:db8:1:2:aaaa:bbbb:cccc:dddd", authenticated: false);
        var second = CreateContext("2001:db8:1:2::1", authenticated: false);

        Assert.Multiple(() =>
        {
            Assert.That(AnonymousRateLimiter.GetClientKey(first), Is.EqualTo("2001:db8:1:2::/64"));
            Assert.That(AnonymousRateLimiter.GetClientKey(second), Is.EqualTo("2001:db8:1:2::/64"));
        });
    }

    [Test]
    public void GetClientKey_WhenIpv4MappedToIpv6_ReturnsIpv4()
    {
        var httpContext = CreateContext("::ffff:203.0.113.5", authenticated: false);

        Assert.That(AnonymousRateLimiter.GetClientKey(httpContext), Is.EqualTo("203.0.113.5"));
    }

    [Test]
    public void Create_WhenSameIpv6Prefix_SharesLimit()
    {
        using var limiter = AnonymousRateLimiter.Create(1);

        using var first = limiter.AttemptAcquire(CreateContext("2001:db8:1:2::1", authenticated: false));
        using var rotated = limiter.AttemptAcquire(CreateContext("2001:db8:1:2::2", authenticated: false));

        Assert.Multiple(() =>
        {
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(rotated.IsAcquired, Is.False);
        });
    }

    /// <summary>
    /// 建立指定 IP 與登入狀態的請求
    /// </summary>
    /// <param name="ip">IP；null 表示取不到</param>
    /// <param name="authenticated">是否登入</param>
    /// <returns>請求</returns>
    private static DefaultHttpContext CreateContext(string? ip, bool authenticated)
    {
        var identity = authenticated
            ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "TestAuth")
            : new ClaimsIdentity();

        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        httpContext.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        return httpContext;
    }
}
