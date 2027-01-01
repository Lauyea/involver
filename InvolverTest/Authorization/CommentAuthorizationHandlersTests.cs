using DataAccess.Models;

using Involver.Authorization.Comment;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 留言的擁有者
    /// </summary>
    [TestFixture]
    public class CommentIsOwnerAuthorizationHandlerTests : OwnerAuthorizationHandlerTestsBase<Comment>
    {
        protected override IAuthorizationHandler CreateHandler() => new CommentIsOwnerAuthorizationHandler(CreateUserManager());

        protected override Comment CreateResource(string ownerId) => new Comment { Content = "內容", ProfileID = ownerId };

        protected override Comment CreateResourceOfBannedOwner() => new Comment { Content = "內容", ProfileID = OwnerId, Profile = CreateBannedOwner() };
    }

    /// <summary>
    /// 留言的管理者
    /// </summary>
    [TestFixture]
    public class CommentManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Comment>
    {
        protected override string ManagerRole => "CommentManagers";

        protected override IAuthorizationHandler CreateHandler() => new CommentManagerAuthorizationHandler();

        protected override Comment CreateResource(string ownerId) => new Comment { Content = "內容", ProfileID = ownerId };
    }

    /// <summary>
    /// 留言的管理員
    /// </summary>
    [TestFixture]
    public class CommentAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Comment>
    {
        protected override string AdministratorsRole => "CommentAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new CommentAdministratorsAuthorizationHandler();

        protected override Comment CreateResource(string ownerId) => new Comment { Content = "內容", ProfileID = ownerId };
    }
}
