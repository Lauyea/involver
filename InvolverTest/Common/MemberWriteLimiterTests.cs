using System;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Threading.RateLimiting;

using Involver.Common;
using Involver.Controllers;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="MemberWriteLimiter"/> 的測試
/// </summary>
[TestFixture]
public class MemberWriteLimiterTests
{
    [TestCase(null)]
    [TestCase(MemberWriteGroup.Publish)]
    [TestCase(MemberWriteGroup.Reading)]
    [TestCase(MemberWriteGroup.Feed)]
    public void Create_WithWrites_RejectsOverMinuteLimit(MemberWriteGroup? group)
    {
        using var limiter = MemberWriteLimiter.Create(enabled: true);
        var limit = MemberWriteLimiter.GetPermitPerMinute(group ?? MemberWriteGroup.General);

        Assert.That(CountAllowed(limiter, limit + 5, "member", group), Is.EqualTo(limit));
    }

    [Test]
    public void Create_WithDifferentMembersOnSameIp_CountsSeparately()
    {
        using var limiter = MemberWriteLimiter.Create(enabled: true);
        CountAllowed(limiter, 100, "first", MemberWriteGroup.Publish);

        Assert.That(CountAllowed(limiter, 1, "second", MemberWriteGroup.Publish), Is.EqualTo(1));
    }

    [Test]
    public void Create_WithDifferentGroups_CountsSeparately()
    {
        using var limiter = MemberWriteLimiter.Create(enabled: true);
        CountAllowed(limiter, 100, "member", MemberWriteGroup.Publish);

        Assert.That(CountAllowed(limiter, 1, "member", MemberWriteGroup.Reading), Is.EqualTo(1));
        Assert.That(CountAllowed(limiter, 1, "member", group: null), Is.EqualTo(1));
    }

    [TestCase("GET", "member", true, true)]
    [TestCase("POST", null, true, true)]
    [TestCase("POST", "member", false, true)]
    [TestCase("POST", "member", true, false)]
    public void Create_WithReadAnonymousPageOrDisabled_NeverRejects(string method, string? memberId, bool isApi, bool enabled)
    {
        using var limiter = MemberWriteLimiter.Create(enabled);

        Assert.That(CountAllowed(limiter, 200, memberId, MemberWriteGroup.Publish, method, isApi), Is.EqualTo(200));
    }

    [TestCase(MemberWriteGroup.Publish)]
    [TestCase(MemberWriteGroup.Feed)]
    public void CreateWindow_WithDay_RejectsOverDayLimit(MemberWriteGroup group)
    {
        using var limiter = MemberWriteLimiter.CreateWindow(enabled: true, MemberWriteLimiter.GetPermitPerDay, TimeSpan.FromDays(1));
        var limit = MemberWriteLimiter.GetPermitPerDay(group)!.Value;

        Assert.That(CountAllowed(limiter, limit + 5, "member", group), Is.EqualTo(limit));
    }

    [Test]
    public void GetPermitPerDay_ByGroup_LimitsGroupsThatKeepAddingData()
    {
        Assert.That(MemberWriteLimiter.GetPermitPerDay(MemberWriteGroup.General), Is.Null);
        foreach (var group in Enum.GetValues<MemberWriteGroup>().Where(g => g != MemberWriteGroup.General))
        {
            Assert.That(MemberWriteLimiter.GetPermitPerDay(group), Is.GreaterThan(MemberWriteLimiter.GetPermitPerMinute(group)), $"{group}");
        }
    }

    [TestCase(typeof(CommentsApiController), nameof(CommentsApiController.CreateCommentAsync), MemberWriteGroup.Publish)]
    [TestCase(typeof(MessagesApiController), nameof(MessagesApiController.CreateMessageAsync), MemberWriteGroup.Publish)]
    [TestCase(typeof(VotingsApiController), nameof(VotingsApiController.CreateVotingAsync), MemberWriteGroup.Publish)]
    [TestCase(typeof(ContentListsApiController), nameof(ContentListsApiController.CreateListAsync), MemberWriteGroup.Publish)]
    [TestCase(typeof(ViewsApiController), nameof(ViewsApiController.CreateViewAsync), MemberWriteGroup.Reading)]
    [TestCase(typeof(EpisodeReadsApiController), nameof(EpisodeReadsApiController.UpdateReadAsync), MemberWriteGroup.Reading)]
    [TestCase(typeof(SharesApiController), nameof(SharesApiController.PostShareAsync), MemberWriteGroup.Reading)]
    [TestCase(typeof(SharesApiController), nameof(SharesApiController.PostVisitAsync), MemberWriteGroup.Reading)]
    [TestCase(typeof(RecommendationsApiController), nameof(RecommendationsApiController.CreateImpressionsAsync), MemberWriteGroup.Feed)]
    [TestCase(typeof(RecommendationsApiController), nameof(RecommendationsApiController.CreateClickAsync), MemberWriteGroup.Feed)]
    public void WriteApis_HaveExpectedGroup(Type controller, string action, MemberWriteGroup expected)
    {
        var attribute = controller.GetMethod(action)?.GetCustomAttribute<MemberWriteGroupAttribute>()
            ?? controller.GetCustomAttribute<MemberWriteGroupAttribute>();

        Assert.That(attribute?.Group, Is.EqualTo(expected));
    }

    /// <summary>
    /// 連續送出請求，計算沒有被擋下的次數
    /// </summary>
    /// <param name="limiter">限流器</param>
    /// <param name="count">送出幾次</param>
    /// <param name="memberId">會員 ID；未登入時為 null</param>
    /// <param name="group">API 標記的分組；沒有標記時為 null</param>
    /// <param name="method">HTTP 方法</param>
    /// <param name="isApi">是否為 API；false 是頁面</param>
    /// <returns>沒有被擋下的次數</returns>
    private static int CountAllowed(PartitionedRateLimiter<HttpContext> limiter, int count, string? memberId, MemberWriteGroup? group, string method = "POST", bool isApi = true)
    {
        var allowed = 0;
        for (var i = 0; i < count; i++)
        {
            object?[] metadata = [isApi ? new ControllerActionDescriptor() : null, group is { } value ? new MemberWriteGroupAttribute(value) : null];
            var context = new DefaultHttpContext();
            context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata.OfType<object>()), "api"));
            context.Request.Method = method;
            context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
            if (memberId != null)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, memberId)], "Test"));
            }

            using var lease = limiter.AttemptAcquire(context);
            allowed += lease.IsAcquired ? 1 : 0;
        }

        return allowed;
    }
}
