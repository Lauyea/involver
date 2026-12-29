using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Controllers;
using Involver.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Controllers;

/// <summary>
/// ViewsApiController 的測試：觀看紀錄的工作階段識別碼只接受 GUID
/// </summary>
[TestFixture]
public class ViewsApiControllerTests
{
    private const string ExistingSessionId = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    /// <summary>
    /// 帶著指定的工作階段 cookie 回報一次觀看
    /// </summary>
    /// <param name="cookieValue">cookie 的值；null 代表沒有 cookie</param>
    /// <returns>交給觀看紀錄服務的識別碼，以及回應寫入的工作階段 cookie（沒有寫入時為 null）</returns>
    private static async Task<(string? SessionId, SetCookieHeaderValue? SetCookie)> CreateViewWithCookieAsync(string? cookieValue)
    {
        string? recordedSessionId = null;
        var viewRecordService = Substitute.For<IViewRecordService>();
        viewRecordService
            .RecordAsync(Arg.Any<ViewTargetType>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Do<string>(id => recordedSessionId = id), Arg.Any<CancellationToken>())
            .Returns(true);

        using var userManager = new UserManager<InvolverUser>(
            Substitute.For<IUserStore<InvolverUser>>(),
            Options.Create(new IdentityOptions()),
            new PasswordHasher<InvolverUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<InvolverUser>>.Instance);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
        if (cookieValue != null)
        {
            httpContext.Request.Headers.Cookie = $"{ViewsApiController.SessionCookieName}={cookieValue}";
        }

        var controller = new ViewsApiController(viewRecordService, userManager, Substitute.For<IAchievementService>())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var result = await controller.CreateViewAsync(
            new ViewsApiController.ViewRequest { ContentType = nameof(ViewTargetType.Novel), ContentId = "1" },
            CancellationToken.None);
        Assert.That(result, Is.InstanceOf<NoContentResult>());

        var setCookie = SetCookieHeaderValue.ParseList([.. httpContext.Response.Headers.SetCookie.OfType<string>()])
            .SingleOrDefault(c => c.Name == ViewsApiController.SessionCookieName);
        return (recordedSessionId, setCookie);
    }

    /// <summary>
    /// 確認建立了新的識別碼（格式 D 的 GUID），而且寫回 cookie 的是同一個值
    /// </summary>
    /// <param name="sessionId">交給觀看紀錄服務的識別碼</param>
    /// <param name="setCookie">回應寫入的 cookie</param>
    private static void AssertNewSession(string? sessionId, SetCookieHeaderValue? setCookie)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Guid.TryParseExact(sessionId, "D", out _), Is.True, "識別碼應是格式 D 的 GUID");
            Assert.That(setCookie?.Value.ToString(), Is.EqualTo(sessionId), "cookie 應寫回同一個識別碼");
            Assert.That(setCookie?.HttpOnly, Is.True);
        });
    }

    [Test]
    public async Task CreateViewAsync_WithGuidCookie_ReusesSessionId()
    {
        var (sessionId, setCookie) = await CreateViewWithCookieAsync(ExistingSessionId);

        Assert.Multiple(() =>
        {
            Assert.That(sessionId, Is.EqualTo(ExistingSessionId));
            Assert.That(setCookie, Is.Null, "合格的 cookie 不必重寫");
        });
    }

    [TestCase("3F2504E0-4F89-41D3-9A0C-0305E82C3301")]
    [TestCase("3f2504e04f8941d39a0c0305e82c3301")]
    [TestCase("{3f2504e0-4f89-41d3-9a0c-0305e82c3301}")]
    public async Task CreateViewAsync_WithOtherGuidFormat_NormalizesSessionId(string cookieValue)
    {
        var (sessionId, _) = await CreateViewWithCookieAsync(cookieValue);

        Assert.That(sessionId, Is.EqualTo(ExistingSessionId));
    }

    [Test]
    public async Task CreateViewAsync_WithOverlongCookie_CreatesNewSessionId()
    {
        var (sessionId, setCookie) = await CreateViewWithCookieAsync(ExistingSessionId + new string('a', 4000));

        AssertNewSession(sessionId, setCookie);
    }

    [TestCase("session-1")]
    [TestCase("")]
    public async Task CreateViewAsync_WithNonGuidCookie_CreatesNewSessionId(string cookieValue)
    {
        var (sessionId, setCookie) = await CreateViewWithCookieAsync(cookieValue);

        AssertNewSession(sessionId, setCookie);
    }

    [Test]
    public async Task CreateViewAsync_WithoutCookie_CreatesNewSessionId()
    {
        var (sessionId, setCookie) = await CreateViewWithCookieAsync(null);

        AssertNewSession(sessionId, setCookie);
    }
}
