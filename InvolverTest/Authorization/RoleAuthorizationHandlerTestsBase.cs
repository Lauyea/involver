using System.Threading.Tasks;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 管理者（*Managers）handler 的共用規則：只能執行一種操作（封鎖），其他操作與其他角色都不放行
    /// </summary>
    /// <typeparam name="TResource">handler 判斷的資料</typeparam>
    public abstract class ManagerAuthorizationHandlerTestsBase<TResource> : AuthorizationHandlerTestsBase<TResource>
        where TResource : class
    {
        /// <summary>
        /// 這個 handler 認得的角色
        /// </summary>
        protected abstract string ManagerRole { get; }

        /// <summary>
        /// 管理者可以執行的操作
        /// </summary>
        protected virtual string ManagerOperation => "Block";

        [TestCaseSource(nameof(Roles))]
        public async Task HandleAsync_ForEachRole_AllowsManagerOperationOnlyForItsOwnRole(string? role)
        {
            string[] allowed = role == ManagerRole ? [ManagerOperation] : [];

            await AssertAllowedOperationsAsync(CreateUser(OtherId, role), CreateResource(OwnerId), allowed);
        }

        [Test]
        public async Task HandleAsync_WhenUserIsOwnerWithoutRole_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateUser(OwnerId), CreateResource(OwnerId));
        }

        [Test]
        public async Task HandleAsync_WhenAnonymous_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateAnonymous(), CreateResource(OwnerId));
            await AssertAllowedOperationsAsync(null, CreateResource(OwnerId));
        }

        [Test]
        public async Task HandleAsync_WhenResourceIsNull_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateUser(OtherId, ManagerRole), null);
        }
    }

    /// <summary>
    /// 管理員（*Administrators）handler 的共用規則：可以執行所有操作，其他角色都不放行
    /// </summary>
    /// <typeparam name="TResource">handler 判斷的資料</typeparam>
    public abstract class AdministratorsAuthorizationHandlerTestsBase<TResource> : AuthorizationHandlerTestsBase<TResource>
        where TResource : class
    {
        /// <summary>
        /// 這個 handler 認得的角色
        /// </summary>
        protected abstract string AdministratorsRole { get; }

        [TestCaseSource(nameof(Roles))]
        public async Task HandleAsync_ForEachRole_AllowsEverythingOnlyForItsOwnRole(string? role)
        {
            string[] allowed = role == AdministratorsRole ? AllOperations : [];

            await AssertAllowedOperationsAsync(CreateUser(OtherId, role), CreateResource(OwnerId), allowed);
        }

        [Test]
        public async Task HandleAsync_WhenUserIsOwnerWithoutRole_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateUser(OwnerId), CreateResource(OwnerId));
        }

        [Test]
        public async Task HandleAsync_WhenAnonymous_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateAnonymous(), CreateResource(OwnerId));
            await AssertAllowedOperationsAsync(null, CreateResource(OwnerId));
        }

        // ASP.NET Core 只在資料的型別相符時才呼叫 handler，所以管理員也不會通過
        [Test]
        public async Task HandleAsync_WhenResourceIsNull_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateUser(OtherId, AdministratorsRole), null);
        }
    }
}
