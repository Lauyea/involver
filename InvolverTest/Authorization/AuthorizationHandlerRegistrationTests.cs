using System.Linq;

using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 授權 handler 的註冊：漏掉註冊時不會報錯，只會讓有權限的人也不能操作
    /// </summary>
    [TestFixture]
    public class AuthorizationHandlerRegistrationTests
    {
        [Test]
        public void AddAuthorizationHandlers_RegistersEveryHandlerOnce()
        {
            var services = new ServiceCollection();
            ServiceExtension.AddAuthorizationHandlers(services);

            var registered = services
                .Where(s => s.ServiceType == typeof(IAuthorizationHandler))
                .Select(s => s.ImplementationType);
            var defined = typeof(ServiceExtension).Assembly.GetTypes()
                .Where(t => t.IsAssignableTo(typeof(IAuthorizationHandler)) && !t.IsAbstract)
                .ToList();

            Assert.That(defined, Is.Not.Empty);
            Assert.That(registered, Is.EquivalentTo(defined));
        }
    }
}
