using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Involver.Services.Recaptcha;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class RequireRecaptchaAttributeTests
    {
        private const string Token = "token-from-browser";

        private IRecaptchaVerifier _verifier = null!;

        [SetUp]
        public void SetUp()
        {
            _verifier = Substitute.For<IRecaptchaVerifier>();
            _verifier.VerifyAsync(default!, default!, default!, default)
                .ReturnsForAnyArgs(RecaptchaVerificationResult.Passed(0.9));
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenVerificationFails_AddsModelErrorAndRunsHandler()
        {
            _verifier.VerifyAsync(default!, default!, default!, default)
                .ReturnsForAnyArgs(RecaptchaVerificationResult.Failed("low-score", 0.1));
            var attribute = new RequireRecaptchaAttribute("Register");
            var context = CreateContext(HttpMethods.Post, handlerName: null);
            var nextCalled = false;

            await attribute.OnPageHandlerExecutionAsync(context, () => Next(ref nextCalled));

            Assert.That(context.ModelState.IsValid, Is.False);
            Assert.That(context.ModelState[string.Empty]!.Errors[0].ErrorMessage, Is.EqualTo(RequireRecaptchaAttribute.FailureMessage));
            Assert.That(nextCalled, Is.True);
            await _verifier.Received(1).VerifyAsync(Token, "Register", "involver.tw", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenVerificationPasses_KeepsModelStateValid()
        {
            var attribute = new RequireRecaptchaAttribute("Register");
            var context = CreateContext(HttpMethods.Post, handlerName: null);
            var nextCalled = false;

            await attribute.OnPageHandlerExecutionAsync(context, () => Next(ref nextCalled));

            Assert.That(context.ModelState.IsValid, Is.True);
            Assert.That(nextCalled, Is.True);
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenGet_SkipsVerification()
        {
            var attribute = new RequireRecaptchaAttribute("Register");
            var context = CreateContext(HttpMethods.Get, handlerName: null);
            var nextCalled = false;

            await attribute.OnPageHandlerExecutionAsync(context, () => Next(ref nextCalled));

            Assert.That(nextCalled, Is.True);
            await _verifier.DidNotReceiveWithAnyArgs().VerifyAsync(default!, default!, default!, default);
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenHandlerNotListed_SkipsVerification()
        {
            var attribute = new RequireRecaptchaAttribute("ExternalLoginConfirmation") { Handlers = ["Confirmation"] };
            var context = CreateContext(HttpMethods.Post, handlerName: null);
            var nextCalled = false;

            await attribute.OnPageHandlerExecutionAsync(context, () => Next(ref nextCalled));

            Assert.That(nextCalled, Is.True);
            await _verifier.DidNotReceiveWithAnyArgs().VerifyAsync(default!, default!, default!, default);
        }

        [Test]
        public async Task OnPageHandlerExecutionAsync_WhenHandlerListed_Verifies()
        {
            var attribute = new RequireRecaptchaAttribute("ExternalLoginConfirmation") { Handlers = ["Confirmation"] };
            var context = CreateContext(HttpMethods.Post, handlerName: "Confirmation");
            var nextCalled = false;

            await attribute.OnPageHandlerExecutionAsync(context, () => Next(ref nextCalled));

            await _verifier.Received(1).VerifyAsync(Token, "ExternalLoginConfirmation", "involver.tw", Arg.Any<CancellationToken>());
        }

        private PageHandlerExecutingContext CreateContext(string method, string? handlerName)
        {
            var httpContext = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection()
                    .AddSingleton(_verifier)
                    .BuildServiceProvider(),
            };
            httpContext.Request.Method = method;
            httpContext.Request.Host = new HostString("involver.tw");
            if (method == HttpMethods.Post)
            {
                httpContext.Request.ContentType = "application/x-www-form-urlencoded";
                httpContext.Request.Form = new FormCollection(new Dictionary<string, StringValues>
                {
                    [RequireRecaptchaAttribute.TokenFieldName] = Token,
                });
            }

            var actionContext = new ActionContext(httpContext, new RouteData(), new CompiledPageActionDescriptor(), new ModelStateDictionary());
            var pageContext = new PageContext(actionContext);
            var handler = new HandlerMethodDescriptor { Name = handlerName };

            return new PageHandlerExecutingContext(pageContext, new List<IFilterMetadata>(), handler, new Dictionary<string, object?>(), new object());
        }

        private static Task<PageHandlerExecutedContext> Next(ref bool called)
        {
            called = true;
            return Task.FromResult<PageHandlerExecutedContext>(null!);
        }
    }
}
