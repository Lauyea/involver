using DataAccess.Models.StatisticalData;

using Involver.Authorization.Payment;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 金流紀錄的管理者
    /// </summary>
    [TestFixture]
    public class PaymentManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Payment>
    {
        protected override string ManagerRole => "PaymentManagers";

        protected override IAuthorizationHandler CreateHandler() => new PaymentManagerAuthorizationHandler();

        protected override Payment CreateResource(string ownerId) => new Payment { InvolverID = ownerId };
    }

    /// <summary>
    /// 金流紀錄的管理員
    /// </summary>
    [TestFixture]
    public class PaymentAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Payment>
    {
        protected override string AdministratorsRole => "PaymentAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new PaymentAdministratorsAuthorizationHandler();

        protected override Payment CreateResource(string ownerId) => new Payment { InvolverID = ownerId };
    }
}
