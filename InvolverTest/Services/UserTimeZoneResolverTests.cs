using System;
using System.Security.Claims;

using DataAccess.Services;

using Involver.Services;

using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>
/// <see cref="UserTimeZoneResolver"/> 的測試：只有瀏覽者本人的 tz cookie 有效，其他情況用台灣時間
/// </summary>
[TestFixture]
public class UserTimeZoneResolverTests
{
    private const string UserId = "reader";

    private static readonly DateTimeOffset Winter = new(2026, 1, 15, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void GetUtcOffset_WithUserCookie_ReturnsCookieTimeZoneOffset()
    {
        var resolver = CreateResolver(UserId, "America%2FNew_York");

        Assert.That(resolver.GetUtcOffset(UserId, Winter), Is.EqualTo(TimeSpan.FromHours(-5)));
    }

    [Test]
    public void GetUtcOffset_WhenEvaluatingAnotherUser_ReturnsTaiwanOffset()
    {
        var resolver = CreateResolver("someone-else", "America%2FNew_York");

        Assert.That(resolver.GetUtcOffset(UserId, Winter), Is.EqualTo(EpisodePublishing.TaiwanOffset));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("Not%2FA_Zone")]
    public void GetUtcOffset_WhenCookieMissingOrUnknown_ReturnsTaiwanOffset(string? cookie)
    {
        var resolver = CreateResolver(UserId, cookie);

        Assert.That(resolver.GetUtcOffset(UserId, Winter), Is.EqualTo(EpisodePublishing.TaiwanOffset));
    }

    [Test]
    public void GetUtcOffset_WithoutHttpContext_ReturnsTaiwanOffset()
    {
        var resolver = new UserTimeZoneResolver(new HttpContextAccessor());

        Assert.That(resolver.GetUtcOffset(UserId, Winter), Is.EqualTo(EpisodePublishing.TaiwanOffset));
    }

    /// <summary>
    /// 建立以指定使用者登入、帶著 tz cookie 的請求
    /// </summary>
    /// <param name="signedInUserId">登入的使用者</param>
    /// <param name="cookie">tz cookie 的原始值；null 表示沒有 cookie</param>
    /// <returns>解析器</returns>
    private static UserTimeZoneResolver CreateResolver(string signedInUserId, string? cookie)
    {
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, signedInUserId)], "Test")),
        };
        if (cookie != null)
        {
            httpContext.Request.Headers.Cookie = $"{UserTimeZoneResolver.CookieName}={cookie}";
        }

        return new UserTimeZoneResolver(new HttpContextAccessor { HttpContext = httpContext });
    }
}
