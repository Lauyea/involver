using DataAccess.Models.NovelModel;

using Involver.Authorization.Novel;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 創作（章節也用創作判斷）的擁有者
    /// </summary>
    [TestFixture]
    public class NovelIsOwnerAuthorizationHandlerTests : OwnerAuthorizationHandlerTestsBase<Novel>
    {
        protected override IAuthorizationHandler CreateHandler() => new NovelIsOwnerAuthorizationHandler(CreateUserManager());

        protected override Novel CreateResource(string ownerId) => new Novel { Title = "標題", Introduction = "介紹", ProfileID = ownerId };

        protected override Novel CreateResourceOfBannedOwner() => new Novel { Title = "標題", Introduction = "介紹", ProfileID = OwnerId, Profile = CreateBannedOwner() };
    }

    /// <summary>
    /// 創作（章節也用創作判斷）的管理者
    /// </summary>
    [TestFixture]
    public class NovelManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Novel>
    {
        protected override string ManagerRole => "NovelManagers";

        protected override IAuthorizationHandler CreateHandler() => new NovelManagerAuthorizationHandler();

        protected override Novel CreateResource(string ownerId) => new Novel { Title = "標題", Introduction = "介紹", ProfileID = ownerId };
    }

    /// <summary>
    /// 創作（章節也用創作判斷）的管理員
    /// </summary>
    [TestFixture]
    public class NovelAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Novel>
    {
        protected override string AdministratorsRole => "NovelAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new NovelAdministratorsAuthorizationHandler();

        protected override Novel CreateResource(string ownerId) => new Novel { Title = "標題", Introduction = "介紹", ProfileID = ownerId };
    }
}
