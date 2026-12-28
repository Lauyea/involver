using System;
using System.Net;
using System.Reflection;
using System.Threading.RateLimiting;

using Involver.Common;
using Involver.Pages.Functions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="RateLimitPolicies"/> 的測試
/// </summary>
[TestFixture]
public class RateLimitPoliciesTests
{
    [Test]
    public void LimitPosts_WithPosts_RejectsOverLimitPerClient()
    {
        using var limiter = CreateLimiter(2);

        Assert.Multiple(() =>
        {
            Assert.That(IsAllowed(limiter, "POST", "203.0.113.5"), Is.True);
            Assert.That(IsAllowed(limiter, "POST", "203.0.113.5"), Is.True);
            Assert.That(IsAllowed(limiter, "POST", "203.0.113.5"), Is.False);
            Assert.That(IsAllowed(limiter, "POST", "203.0.113.6"), Is.True);
        });
    }

    [Test]
    public void LimitPosts_WithAddressesInSameIpv6Prefix_SharesLimit()
    {
        using var limiter = CreateLimiter(1);

        Assert.That(IsAllowed(limiter, "POST", "2001:db8:1:2::1"), Is.True);
        Assert.That(IsAllowed(limiter, "POST", "2001:db8:1:2::2"), Is.False);
    }

    [Test]
    public void LimitPosts_WithGets_NeverRejects()
    {
        using var limiter = CreateLimiter(1);

        for (var i = 0; i < 5; i++)
        {
            Assert.That(IsAllowed(limiter, "GET", "203.0.113.5"), Is.True);
        }

        Assert.That(IsAllowed(limiter, "POST", "203.0.113.5"), Is.True);
    }

    [Test]
    public void CreateExtraLimiter_WithMatchingPolicy_LimitsPosts()
    {
        using var limiter = RateLimitPolicies.CreateExtraLimiter(RateLimitPolicies.PreviewCreate, 1, TimeSpan.FromMinutes(10));

        Assert.That(IsAllowed(limiter, "POST", "203.0.113.5", RateLimitPolicies.PreviewCreate), Is.True);
        Assert.That(IsAllowed(limiter, "POST", "203.0.113.5", RateLimitPolicies.PreviewCreate), Is.False);
        Assert.That(IsAllowed(limiter, "GET", "203.0.113.5", RateLimitPolicies.PreviewCreate), Is.True);
    }

    [TestCase(null)]
    [TestCase(RateLimitPolicies.ToolSubmit)]
    public void CreateExtraLimiter_WithOtherPolicy_NeverRejects(string? policy)
    {
        using var limiter = RateLimitPolicies.CreateExtraLimiter(RateLimitPolicies.PreviewCreate, 1, TimeSpan.FromMinutes(10));

        for (var i = 0; i < 3; i++)
        {
            Assert.That(IsAllowed(limiter, "POST", "203.0.113.5", policy), Is.True);
        }
    }

    [TestCase(typeof(PreviewModel), RateLimitPolicies.PreviewCreate)]
    [TestCase(typeof(MarkdownToHtmlModel), RateLimitPolicies.ToolSubmit)]
    public void ToolPages_HaveRateLimitPolicy(Type page, string policy)
    {
        Assert.That(page.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName, Is.EqualTo(policy));
    }

    /// <summary>
    /// 建立用 <see cref="RateLimitPolicies.LimitPosts"/> 分區的限流器
    /// </summary>
    /// <param name="permitLimit">時間窗內最多幾次</param>
    /// <returns>限流器</returns>
    private static PartitionedRateLimiter<HttpContext> CreateLimiter(int permitLimit) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPolicies.LimitPosts(context, permitLimit, TimeSpan.FromMinutes(10)));

    /// <summary>
    /// 送出一個請求，看有沒有被限流
    /// </summary>
    /// <param name="limiter">限流器</param>
    /// <param name="method">HTTP 方法</param>
    /// <param name="ip">來源 IP</param>
    /// <param name="policy">頁面套用的 policy；沒有時為 null</param>
    /// <returns>沒有被擋下時為 true</returns>
    private static bool IsAllowed(PartitionedRateLimiter<HttpContext> limiter, string method, string ip, string? policy = null)
    {
        var context = new DefaultHttpContext();
        if (policy != null)
        {
            context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new EnableRateLimitingAttribute(policy)), "page"));
        }

        context.Request.Method = method;
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        using var lease = limiter.AttemptAcquire(context);
        return lease.IsAcquired;
    }
}
