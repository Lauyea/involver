using System.Linq;

using Involver.Pages;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

using NUnit.Framework;

namespace InvolverTest.Pages
{
    /// <summary>
    /// 404 頁的測試：一律回 404，而且不蓋掉其他錯誤的狀態碼
    /// </summary>
    [TestFixture]
    public class NotFoundModelTests
    {
        [Test]
        public void NotFoundModel_Attributes_AllowAnonymous()
        {
            var attributes = typeof(NotFoundModel).GetCustomAttributes(inherit: true);

            Assert.That(attributes.OfType<AllowAnonymousAttribute>(), Is.Not.Empty);
        }

        [TestCase(false, StatusCodes.Status200OK)]
        [TestCase(true, StatusCodes.Status404NotFound)]
        public void OnGet_WithNotFoundOrDirectVisit_ReturnsPageWith404(bool isReExecuted, int statusCode)
        {
            var model = CreateModel(isReExecuted, statusCode);

            var result = model.OnGet();

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(model.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        [Test]
        public void OnGet_WithOtherError_KeepsStatusCodeWithoutBody()
        {
            var model = CreateModel(isReExecuted: true, StatusCodes.Status400BadRequest);

            var result = model.OnGet();

            Assert.That(result, Is.InstanceOf<EmptyResult>());
            Assert.That(model.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        }

        /// <summary>
        /// 建立 404 頁的 PageModel
        /// </summary>
        /// <param name="isReExecuted">是不是由狀態碼 middleware 重新執行；false 表示直接打開 /NotFound</param>
        /// <param name="statusCode">進入頁面前的狀態碼</param>
        /// <returns>PageModel</returns>
        private static NotFoundModel CreateModel(bool isReExecuted, int statusCode)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Response.StatusCode = statusCode;
            if (isReExecuted)
            {
                httpContext.Features.Set<IStatusCodeReExecuteFeature>(new StatusCodeReExecuteFeature());
            }

            return new NotFoundModel { PageContext = new PageContext { HttpContext = httpContext } };
        }
    }
}
