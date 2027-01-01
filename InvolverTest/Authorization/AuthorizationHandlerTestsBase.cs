using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Authorization.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Identity;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 授權 handler 測試的共用部分：直接執行一個 handler，看它單獨的判斷。
    /// 操作與角色都寫成字串，不用程式裡的常數，常數被改掉時測試才會失敗
    /// </summary>
    /// <typeparam name="TResource">handler 判斷的資料</typeparam>
    public abstract class AuthorizationHandlerTestsBase<TResource>
        where TResource : class
    {
        /// <summary>
        /// 資料的擁有者
        /// </summary>
        protected const string OwnerId = "owner";

        /// <summary>
        /// 另一位會員
        /// </summary>
        protected const string OtherId = "other";

        /// <summary>
        /// 擁有者可以做的操作
        /// </summary>
        protected static readonly string[] OwnerOperations = ["Create", "Read", "Update", "Delete"];

        /// <summary>
        /// 所有操作，加上一個不存在的
        /// </summary>
        protected static readonly string[] AllOperations = [.. OwnerOperations, "Block", "Ban", "Unknown"];

        /// <summary>
        /// 每一種管理角色，以及沒有角色（null）
        /// </summary>
        protected static IEnumerable<string?> Roles => AdminPolicies.AllRoles.Prepend(null);

        /// <summary>
        /// 建立要測試的 handler
        /// </summary>
        /// <returns>handler</returns>
        protected abstract IAuthorizationHandler CreateHandler();

        /// <summary>
        /// 建立一筆資料
        /// </summary>
        /// <param name="ownerId">擁有者 ID</param>
        /// <returns>資料</returns>
        protected abstract TResource CreateResource(string ownerId);

        /// <summary>
        /// 建立登入的會員
        /// </summary>
        /// <param name="userId">會員 ID</param>
        /// <param name="role">角色；null 為沒有角色</param>
        /// <returns>會員</returns>
        protected static ClaimsPrincipal CreateUser(string userId, string? role = null)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
            if (role != null)
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        }

        /// <summary>
        /// 建立未登入的訪客
        /// </summary>
        /// <returns>訪客</returns>
        protected static ClaimsPrincipal CreateAnonymous() => new(new ClaimsIdentity());

        /// <summary>
        /// 建立和網站一樣從登入資訊讀出會員 ID 的 UserManager
        /// </summary>
        /// <returns>UserManager</returns>
        protected static UserManager<InvolverUser> CreateUserManager()
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>())
                .Returns(call => call.Arg<ClaimsPrincipal>().FindFirstValue(ClaimTypes.NameIdentifier));
            return userManager;
        }

        /// <summary>
        /// 逐一執行每種操作，檢查只有指定的操作會放行
        /// </summary>
        /// <param name="user">操作的人</param>
        /// <param name="resource">資料</param>
        /// <param name="allowed">預期放行的操作</param>
        protected async Task AssertAllowedOperationsAsync(ClaimsPrincipal? user, TResource? resource, params string[] allowed)
        {
            var succeeded = new List<string>();
            foreach (var operation in AllOperations)
            {
                var requirement = new OperationAuthorizationRequirement { Name = operation };
                var context = new AuthorizationHandlerContext([requirement], user!, resource);
                await CreateHandler().HandleAsync(context);

                // handler 只放行、不否決：呼叫 Fail 會讓其他 handler 的放行也失效
                Assert.That(context.HasFailed, Is.False, operation);
                if (context.HasSucceeded)
                {
                    succeeded.Add(operation);
                }
            }

            Assert.That(succeeded, Is.EquivalentTo(allowed));
        }
    }
}
