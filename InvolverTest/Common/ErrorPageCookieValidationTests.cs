using System;
using System.Security.Claims;
using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 只有錯誤頁略過登入狀態的檢查，而且當成未登入；其他請求一律照原本的檢查
    /// </summary>
    [TestFixture]
    public class ErrorPageCookieValidationTests
    {
        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task SkipOnErrorPage_WithRequest_ValidatesExceptOnErrorPage(bool isErrorPage, bool validates)
        {
            var context = CreateContext(isErrorPage);
            var validated = false;

            await ErrorPageCookieValidation.SkipOnErrorPage(_ =>
            {
                validated = true;
                return Task.CompletedTask;
            })(context);

            Assert.Multiple(() =>
            {
                Assert.That(validated, Is.EqualTo(validates));
                Assert.That(context.Principal, validates ? Is.Not.Null : Is.Null);
                Assert.That(context.ShouldRenew, Is.False);
            });
        }

        /// <summary>
        /// 建立檢查登入 cookie 的內容
        /// </summary>
        /// <param name="isErrorPage">是不是因為例外而重新執行錯誤頁</param>
        /// <returns>檢查的內容</returns>
        private static CookieValidatePrincipalContext CreateContext(bool isErrorPage)
        {
            var httpContext = new DefaultHttpContext();
            if (isErrorPage)
            {
                httpContext.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = new InvalidOperationException() });
            }

            const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity("Test")), scheme);
            return new CookieValidatePrincipalContext(
                httpContext,
                new AuthenticationScheme(scheme, null, typeof(CookieAuthenticationHandler)),
                new CookieAuthenticationOptions(),
                ticket);
        }
    }
}
