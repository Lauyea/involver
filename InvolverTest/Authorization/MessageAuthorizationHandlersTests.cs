using DataAccess.Models;

using Involver.Authorization.Message;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 回覆的擁有者
    /// </summary>
    [TestFixture]
    public class MessageIsOwnerAuthorizationHandlerTests : OwnerAuthorizationHandlerTestsBase<Message>
    {
        protected override IAuthorizationHandler CreateHandler() => new MessageIsOwnerAuthorizationHandler(CreateUserManager());

        protected override Message CreateResource(string ownerId) => new Message { Content = "內容", ProfileID = ownerId };

        protected override Message CreateResourceOfBannedOwner() => new Message { Content = "內容", ProfileID = OwnerId, Profile = CreateBannedOwner() };
    }

    /// <summary>
    /// 回覆的管理者
    /// </summary>
    [TestFixture]
    public class MessageManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Message>
    {
        protected override string ManagerRole => "MessageManagers";

        protected override IAuthorizationHandler CreateHandler() => new MessageManagerAuthorizationHandler();

        protected override Message CreateResource(string ownerId) => new Message { Content = "內容", ProfileID = ownerId };
    }

    /// <summary>
    /// 回覆的管理員
    /// </summary>
    [TestFixture]
    public class MessageAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Message>
    {
        protected override string AdministratorsRole => "MessageAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new MessageAdministratorsAuthorizationHandler();

        protected override Message CreateResource(string ownerId) => new Message { Content = "內容", ProfileID = ownerId };
    }
}
