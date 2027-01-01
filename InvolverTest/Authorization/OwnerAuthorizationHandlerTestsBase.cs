using System.Threading.Tasks;

using DataAccess.Models;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 擁有者 handler 的共用規則：擁有者可以新增、讀取、修改、刪除自己的資料，不能封鎖；角色沒有影響
    /// </summary>
    /// <typeparam name="TResource">handler 判斷的資料</typeparam>
    public abstract class OwnerAuthorizationHandlerTestsBase<TResource> : AuthorizationHandlerTestsBase<TResource>
        where TResource : class
    {
        /// <summary>
        /// 建立一筆資料，擁有者（<see cref="AuthorizationHandlerTestsBase{TResource}.OwnerId"/>）是被封鎖的會員
        /// </summary>
        /// <returns>資料</returns>
        protected abstract TResource CreateResourceOfBannedOwner();

        /// <summary>
        /// 建立被封鎖的擁有者
        /// </summary>
        /// <returns>會員資料</returns>
        protected static Profile CreateBannedOwner() => new() { ProfileID = OwnerId, UserName = OwnerId, Banned = true };

        [Test]
        public async Task HandleAsync_WhenUserIsOwner_AllowsOnlyOwnerOperations()
        {
            await AssertAllowedOperationsAsync(CreateUser(OwnerId), CreateResource(OwnerId), OwnerOperations);
        }

        // 管理角色由另外兩個 handler 放行，這裡不看角色
        [TestCaseSource(nameof(Roles))]
        public async Task HandleAsync_WhenUserIsNotOwner_AllowsNothing(string? role)
        {
            await AssertAllowedOperationsAsync(CreateUser(OtherId, role), CreateResource(OwnerId));
        }

        // 會員 ID 比對要分大小寫
        [Test]
        public async Task HandleAsync_WhenUserIdDiffersOnlyInCase_AllowsNothing()
        {
            await AssertAllowedOperationsAsync(CreateUser(OwnerId.ToUpperInvariant()), CreateResource(OwnerId));
        }

        // handler 不看封鎖狀態：被封鎖的會員由全站的 BannedMemberFilter 擋下寫入（見 BannedMemberFilterTests）
        [Test]
        public async Task HandleAsync_WhenOwnerIsBanned_StillAllowsOwnerOperations()
        {
            await AssertAllowedOperationsAsync(CreateUser(OwnerId), CreateResourceOfBannedOwner(), OwnerOperations);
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
            await AssertAllowedOperationsAsync(CreateUser(OwnerId), null);
        }

        // 反映目前的行為，不代表是想要的規則。程式不會建立沒有擁有者的資料
        [Test]
        public async Task HandleAsync_WhenOwnerIdIsMissing_ReflectsCurrentBehavior()
        {
            await AssertAllowedOperationsAsync(CreateUser(OtherId), CreateResource(null!));
            await AssertAllowedOperationsAsync(CreateAnonymous(), CreateResource(null!), OwnerOperations);
        }
    }
}
