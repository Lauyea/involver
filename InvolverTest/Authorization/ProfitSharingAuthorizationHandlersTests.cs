using DataAccess.Models.StatisticalData;

using Involver.Authorization.ProfitSharing;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 分潤的管理者
    /// </summary>
    [TestFixture]
    public class ProfitSharingManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<ProfitSharing>
    {
        protected override string ManagerRole => "ProfitSharingManagers";

        protected override IAuthorizationHandler CreateHandler() => new ProfitSharingManagerAuthorizationHandler();

        protected override ProfitSharing CreateResource(string ownerId) => new ProfitSharing { InvolverID = ownerId };
    }

    /// <summary>
    /// 分潤的管理員
    /// </summary>
    [TestFixture]
    public class ProfitSharingAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<ProfitSharing>
    {
        protected override string AdministratorsRole => "ProfitSharingAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new ProfitSharingAdministratorsAuthorizationHandler();

        protected override ProfitSharing CreateResource(string ownerId) => new ProfitSharing { InvolverID = ownerId };
    }
}
