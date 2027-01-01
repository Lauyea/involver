using DataAccess.Models.NovelModel;

using Involver.Authorization.Voting;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 投票的擁有者
    /// </summary>
    [TestFixture]
    public class VotingIsOwnerAuthorizationHandlerTests : OwnerAuthorizationHandlerTestsBase<Voting>
    {
        protected override IAuthorizationHandler CreateHandler() => new VotingIsOwnerAuthorizationHandler(CreateUserManager());

        protected override Voting CreateResource(string ownerId) => new Voting { Title = "標題", OwnerID = ownerId };

        // 投票只記錄擁有者 ID，沒有連到會員資料
        protected override Voting CreateResourceOfBannedOwner() => CreateResource(OwnerId);
    }

    /// <summary>
    /// 投票的管理者
    /// </summary>
    [TestFixture]
    public class VotingManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Voting>
    {
        protected override string ManagerRole => "VotingManagers";

        protected override IAuthorizationHandler CreateHandler() => new VotingManagerAuthorizationHandler();

        protected override Voting CreateResource(string ownerId) => new Voting { Title = "標題", OwnerID = ownerId };
    }

    /// <summary>
    /// 投票的管理員
    /// </summary>
    [TestFixture]
    public class VotingAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Voting>
    {
        protected override string AdministratorsRole => "VotingAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new VotingAdministratorsAuthorizationHandler();

        protected override Voting CreateResource(string ownerId) => new Voting { Title = "標題", OwnerID = ownerId };
    }
}
