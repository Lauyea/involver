using System.Linq;

using Involver.Pages;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

using NUnit.Framework;

namespace InvolverTest.Pages
{
    /// <summary>
    /// 錯誤頁的測試：未登入者與表單送出出錯時都要看得到，否則 500 會變成 302 或 400
    /// </summary>
    [TestFixture]
    public class ErrorModelTests
    {
        [Test]
        public void ErrorModel_Attributes_AllowAnonymousAndSkipAntiforgery()
        {
            var attributes = typeof(ErrorModel).GetCustomAttributes(inherit: true);

            Assert.That(attributes.OfType<AllowAnonymousAttribute>(), Is.Not.Empty);
            Assert.That(attributes.OfType<IgnoreAntiforgeryTokenAttribute>(), Is.Not.Empty);
        }

        [TestCase("GET", false)]
        [TestCase("POST", true)]
        public void IsFormSubmission_WithMethod_IsTrueOnlyForPost(string method, bool expected)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Method = method;
            var model = new ErrorModel { PageContext = new PageContext { HttpContext = httpContext } };

            Assert.That(model.IsFormSubmission, Is.EqualTo(expected));
        }
    }
}
