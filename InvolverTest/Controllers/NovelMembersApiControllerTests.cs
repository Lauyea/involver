using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Controllers;
using Involver.Models.ViewModels.Api;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// 成員名單的 API（Issue #396）：作者能管理，成員只能看與退出，其他人 404
    /// </summary>
    [TestFixture]
    public class NovelMembersApiControllerTests
    {
        private const string AuthorId = "author";
        private const string MemberId = "member";
        private const string Member2Id = "member2";
        private const string OtherId = "other";
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            await using var context = _database.CreateContext();
            var seqNo = 1;
            foreach (var id in new[] { AuthorId, MemberId, Member2Id, OtherId })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo++ });
            }

            context.Novels.Add(new Novel { NovelID = NovelId, Title = "私人房間", Introduction = "介紹介紹介紹", ProfileID = AuthorId, Visibility = NovelVisibility.MembersOnly });
            context.NovelMembers.Add(new NovelMember { NovelId = NovelId, ProfileId = MemberId, JoinedAt = DateTime.UtcNow });
            context.NovelMembers.Add(new NovelMember { NovelId = NovelId, ProfileId = Member2Id, JoinedAt = DateTime.UtcNow });
            context.NovelInvites.Add(new NovelInvite { NovelId = NovelId, Token = "token", CreatedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(AuthorId, true)]
        [TestCase(MemberId, false)]
        public async Task GetMembersAsync_ByAuthorOrMember_ReturnsInviteUrlOnlyToAuthor(string userId, bool isAuthor)
        {
            await using var context = _database.CreateContext();

            var roster = Roster(await CreateController(context, userId).GetMembersAsync(NovelId, CancellationToken.None));

            Assert.That(roster.IsAuthor, Is.EqualTo(isAuthor));
            Assert.That(roster.InviteUrl != null, Is.EqualTo(isAuthor));
            Assert.That(roster.IsPrivate && roster.IsRestricted, Is.True);
            Assert.That(roster.Members.Select(m => m.Id), Is.EqualTo(new[] { MemberId, Member2Id }));
            Assert.That(roster.Members.Append(roster.Author).Single(p => p.IsYou).Id, Is.EqualTo(userId));
        }

        [TestCase(OtherId)]
        [TestCase(null)]
        public async Task Endpoints_ByOthers_ReturnNotFoundAndChangeNothing(string? userId)
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, userId);

            Assert.That(await controller.GetMembersAsync(NovelId, CancellationToken.None), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.RemoveMemberAsync(NovelId, MemberId, CancellationToken.None), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.CreateInviteAsync(NovelId, CancellationToken.None), Is.InstanceOf<NotFoundResult>());
            await AssertUnchangedAsync();
        }

        [Test]
        public async Task ManagementEndpoints_ByMember_ReturnNotFoundAndChangeNothing()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, MemberId);

            Assert.That(await controller.RemoveMemberAsync(NovelId, Member2Id, CancellationToken.None), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.CreateInviteAsync(NovelId, CancellationToken.None), Is.InstanceOf<NotFoundResult>());
            await AssertUnchangedAsync();
        }

        [Test]
        public async Task RemoveMemberAsync_ByAuthorTwice_ReturnsRosterWithoutMemberAndLink()
        {
            await using var context = _database.CreateContext();
            var controller = CreateController(context, AuthorId);

            var first = Roster(await controller.RemoveMemberAsync(NovelId, MemberId, CancellationToken.None));
            var second = Roster(await controller.RemoveMemberAsync(NovelId, MemberId, CancellationToken.None));

            Assert.That(first.Members.Select(m => m.Id), Is.EqualTo(new[] { Member2Id }));
            Assert.That(first.InviteUrl, Is.Null);
            Assert.That(second.Members.Select(m => m.Id), Is.EqualTo(new[] { Member2Id }));
        }

        [Test]
        public async Task CreateInviteAsync_ByAuthor_ReplacesLink()
        {
            await using var context = _database.CreateContext();

            var roster = Roster(await CreateController(context, AuthorId).CreateInviteAsync(NovelId, CancellationToken.None));

            Assert.That(roster.InviteUrl, Is.Not.Null);
            await using var check = _database.CreateContext();
            Assert.That((await check.NovelInvites.SingleAsync()).Token, Is.Not.EqualTo("token"));
        }

        [Test]
        public async Task LeaveAsync_ByMember_RemovesOnlyThemselvesAndKeepsLink()
        {
            await using var context = _database.CreateContext();

            var result = await CreateController(context, MemberId).LeaveAsync(NovelId, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.NovelMembers.Select(m => m.ProfileId).ToListAsync(), Is.EqualTo(new[] { Member2Id }));
            Assert.That(await check.NovelInvites.AnyAsync(), Is.True);
        }

        /// <summary>
        /// 確認成員與邀請連結都沒有變
        /// </summary>
        private async Task AssertUnchangedAsync()
        {
            await using var check = _database.CreateContext();
            Assert.That(await check.NovelMembers.CountAsync(), Is.EqualTo(2));
            Assert.That((await check.NovelInvites.SingleAsync()).Token, Is.EqualTo("token"));
        }

        /// <summary>
        /// 取出回傳的名單
        /// </summary>
        /// <param name="result">API 的結果</param>
        /// <returns>名單</returns>
        private static NovelMembersDto Roster(IActionResult result) => (NovelMembersDto)((OkObjectResult)result).Value!;

        /// <summary>
        /// 建立以指定使用者登入的 controller
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="userId">登入的使用者；null 是未登入</param>
        /// <returns>controller</returns>
        private static NovelMembersApiController CreateController(ApplicationDbContext context, string? userId)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
            var url = Substitute.For<IUrlHelper>();
            url.ActionContext.Returns(new ActionContext { RouteData = new Microsoft.AspNetCore.Routing.RouteData() });
            url.RouteUrl(Arg.Any<UrlRouteContext>()).Returns("https://example.test/link");

            return new NovelMembersApiController(context, new NovelMemberService(context, Substitute.For<INotificationSetter>()), userManager)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                Url = url,
            };
        }
    }
}
