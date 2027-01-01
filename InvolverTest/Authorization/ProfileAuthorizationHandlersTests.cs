using DataAccess.Models;

using Involver.Authorization.Profile;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 會員資料的擁有者
    /// </summary>
    [TestFixture]
    public class ProfileIsOwnerAuthorizationHandlerTests : OwnerAuthorizationHandlerTestsBase<Profile>
    {
        protected override IAuthorizationHandler CreateHandler() => new ProfileIsOwnerAuthorizationHandler(CreateUserManager());

        protected override Profile CreateResource(string ownerId) => new Profile { ProfileID = ownerId, UserName = "會員" };

        protected override Profile CreateResourceOfBannedOwner() => CreateBannedOwner();
    }

    /// <summary>
    /// 會員資料的管理者
    /// </summary>
    [TestFixture]
    public class ProfileManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Profile>
    {
        protected override string ManagerRole => "ProfileManagers";

        // 會員資料的管理操作是停權，不是封鎖內容
        protected override string ManagerOperation => "Ban";

        protected override IAuthorizationHandler CreateHandler() => new ProfileManagerAuthorizationHandler();

        protected override Profile CreateResource(string ownerId) => new Profile { ProfileID = ownerId, UserName = "會員" };
    }

    /// <summary>
    /// 會員資料的管理員
    /// </summary>
    [TestFixture]
    public class ProfileAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Profile>
    {
        protected override string AdministratorsRole => "ProfileAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new ProfileAdministratorsAuthorizationHandler();

        protected override Profile CreateResource(string ownerId) => new Profile { ProfileID = ownerId, UserName = "會員" };
    }
}
