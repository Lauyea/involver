using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;

using Involver.Areas.Admin.Pages.Users;
using Involver.Areas.Identity;
using Involver.Authorization.Profile;
using Involver.Services.Admin;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Admin.Users
{
    /// <summary>
    /// 任命與移除管理角色之後的登入狀態：後台每個請求都檢查（<see cref="CurrentSignInPageFilter"/>），
    /// 角色有變更的帳號要重新登入，操作者變更自己的角色時不會被登出
    /// </summary>
    [TestFixture]
    public class RoleAssignmentTests
    {
        private const string OperatorId = "operator";
        private const string MemberId = "member";
        private const string Role = "NovelManagers";

        private SqliteTestDatabase _database = null!;
        private IdentityTestBrowser _operator = null!;
        private IdentityTestBrowser _member = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _operator = new IdentityTestBrowser(_database);
            _member = new IdentityTestBrowser(_database);
            await _operator.SendAsync(async r =>
            {
                var seqNo = 0;
                foreach (var id in new[] { OperatorId, MemberId })
                {
                    await r.UserManager.CreateAsync(new InvolverUser { Id = id, UserName = id, Email = $"{id}@example.test" });
                    r.Context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
                }

                await r.Context.SaveChangesAsync();
                await RoleManager(r).CreateAsync(new IdentityRole(Profiles.ProfileAdministratorsRole));
                await RoleManager(r).CreateAsync(new IdentityRole(Role));
                await r.UserManager.AddToRoleAsync(await r.FindUserAsync(OperatorId), Profiles.ProfileAdministratorsRole);
                return await r.UserManager.AddToRoleAsync(await r.FindUserAsync(MemberId), Role);
            });
            await _operator.SignInAsync(OperatorId);
            await _member.SignInAsync(MemberId);
        }

        [TearDown]
        public void TearDown()
        {
            _operator.Dispose();
            _member.Dispose();
            _database.Dispose();
        }

        [Test]
        public async Task RemoveAsync_FromOtherUser_EndsTheirSignInOnly()
        {
            var message = await RemoveAsync(MemberId, Role);

            Assert.That(message, Does.StartWith("已移除"));
            Assert.That(await IsPageExecutedAsync(_member), Is.False);
            Assert.That(await IsPageExecutedAsync(_operator), Is.True);
        }

        [Test]
        public async Task AddThenRemoveAsync_OwnRole_KeepsSignInWithUpdatedRoles()
        {
            await AddAsync(OperatorId, Role);

            Assert.That(await IsPageExecutedAsync(_operator), Is.True);
            Assert.That(await HasRoleClaimAsync(_operator, Role), Is.True);

            await RemoveAsync(OperatorId, Role);

            Assert.That(await IsPageExecutedAsync(_operator), Is.True);
            Assert.That(await HasRoleClaimAsync(_operator, Role), Is.False);
            Assert.That(await HasRoleClaimAsync(_operator, Profiles.ProfileAdministratorsRole), Is.True);
        }

        /// <summary>
        /// 操作者任命角色
        /// </summary>
        /// <param name="userId">對象</param>
        /// <param name="role">角色</param>
        /// <returns>結果訊息</returns>
        private Task<string> AddAsync(string userId, string role) => _operator.SendAsync(r => RoleAssignment.AddAsync(
            r.Context, r.UserManager, RoleManager(r), r.SignInManager, Substitute.For<IAdminAuditService>(), r.HttpContext.User, userId, role, CancellationToken.None));

        /// <summary>
        /// 操作者移除角色
        /// </summary>
        /// <param name="userId">對象</param>
        /// <param name="role">角色</param>
        /// <returns>結果訊息</returns>
        private Task<string> RemoveAsync(string userId, string role) => _operator.SendAsync(r => RoleAssignment.RemoveAsync(
            r.Context, r.UserManager, r.SignInManager, Substitute.For<IAdminAuditService>(), r.HttpContext.User, userId, role, CancellationToken.None));

        /// <summary>
        /// 登入狀態裡有沒有這個角色
        /// </summary>
        /// <param name="browser">瀏覽器</param>
        /// <param name="role">角色</param>
        /// <returns>有的話為 true</returns>
        private static Task<bool> HasRoleClaimAsync(IdentityTestBrowser browser, string role) =>
            browser.SendAsync(r => Task.FromResult(r.HttpContext.User.HasClaim(ClaimTypes.Role, role)));

        /// <summary>
        /// 開啟套用登入檢查的頁面
        /// </summary>
        /// <param name="browser">瀏覽器</param>
        /// <returns>頁面有沒有執行</returns>
        private static Task<bool> IsPageExecutedAsync(IdentityTestBrowser browser) => browser.SendAsync(async r =>
        {
            var pageContext = new PageContext { HttpContext = r.HttpContext, RouteData = new(), ActionDescriptor = new() };
            var context = new PageHandlerExecutingContext(pageContext, [], null, new Dictionary<string, object?>(), new object());
            var isExecuted = false;

            await new CurrentSignInPageFilter(r.SignInManager).OnPageHandlerExecutionAsync(context, () =>
            {
                isExecuted = true;
                return Task.FromResult(new PageHandlerExecutedContext(pageContext, [], null, new object()));
            });

            return isExecuted;
        });

        /// <summary>
        /// 請求的角色管理
        /// </summary>
        /// <param name="request">請求</param>
        /// <returns>角色管理</returns>
        private static RoleManager<IdentityRole> RoleManager(IdentityTestRequest request) =>
            request.HttpContext.RequestServices.GetRequiredService<RoleManager<IdentityRole>>();
    }
}
