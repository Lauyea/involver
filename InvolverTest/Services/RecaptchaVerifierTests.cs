using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Involver.Services.Recaptcha;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class RecaptchaVerifierTests
    {
        private const string Token = "token-from-browser";
        private const string Action = "Register";
        private const string Hostname = "involver.tw";

        private StubHttpMessageHandler _handler = null!;

        [SetUp]
        public void SetUp()
        {
            _handler = new StubHttpMessageHandler();
        }

        [TearDown]
        public void TearDown()
        {
            _handler.Dispose();
        }

        [Test]
        public async Task VerifyAsync_WithValidResponse_ReturnsSuccess()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.9, action: Action, hostname: Hostname));
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.IsSkipped, Is.False);
            Assert.That(result.Score, Is.EqualTo(0.9));
            Assert.That(_handler.RequestUri, Is.EqualTo(new Uri(RecaptchaVerifier.VerifyUrl)));
            Assert.That(_handler.RequestBody, Does.Contain("secret=test-secret").And.Contain($"response={Token}"));
        }

        [Test]
        public async Task VerifyAsync_WhenGoogleRejects_ReturnsFailure()
        {
            _handler.RespondWith("""{"success":false,"error-codes":["invalid-input-response"]}""");
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("rejected:invalid-input-response"));
        }

        [Test]
        public async Task VerifyAsync_WhenActionMismatch_ReturnsFailure()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.9, action: "Login", hostname: Hostname));
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("action-mismatch"));
        }

        [Test]
        public async Task VerifyAsync_WhenHostnameMismatch_ReturnsFailure()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.9, action: Action, hostname: "evil.example"));
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("hostname-mismatch"));
        }

        [Test]
        public async Task VerifyAsync_WhenScoreBelowDefaultThreshold_ReturnsFailure()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.3, action: Action, hostname: Hostname));
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("low-score"));
            Assert.That(result.Score, Is.EqualTo(0.3));
        }

        [Test]
        public async Task VerifyAsync_WhenScoreAboveConfiguredThreshold_ReturnsSuccess()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.3, action: Action, hostname: Hostname));
            var verifier = CreateVerifier(extraSettings: new() { [RecaptchaVerifier.MinScoreSetting] = "0.2" });

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.True);
        }

        [Test]
        public async Task VerifyAsync_WhenGoogleTimesOut_ReturnsFailure()
        {
            _handler.Throw(new TaskCanceledException("timeout", new TimeoutException()));
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("unavailable"));
        }

        [Test]
        public async Task VerifyAsync_WhenGoogleReturnsServerError_ReturnsFailure()
        {
            _handler.RespondWith("error", HttpStatusCode.InternalServerError);
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("http-500"));
        }

        [Test]
        public async Task VerifyAsync_WhenTokenMissing_ReturnsFailureWithoutCallingGoogle()
        {
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(null, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("missing-token"));
            Assert.That(_handler.CallCount, Is.Zero);
        }

        [Test]
        public async Task VerifyAsync_WhenSecretMissingInProduction_ReturnsFailure()
        {
            var verifier = CreateVerifier(secretKey: null, environmentName: Environments.Production);

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("missing-secret"));
            Assert.That(_handler.CallCount, Is.Zero);
        }

        [Test]
        public async Task VerifyAsync_WhenSecretMissingInDevelopment_ReturnsSkipped()
        {
            var verifier = CreateVerifier(secretKey: null, environmentName: Environments.Development);

            var result = await verifier.VerifyAsync(null, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.IsSkipped, Is.True);
            Assert.That(_handler.CallCount, Is.Zero);
        }

        [Test]
        public async Task VerifyAsync_WhenSiteKeyMissingInDevelopment_ReturnsSkipped()
        {
            var verifier = CreateVerifier(siteKey: null, environmentName: Environments.Development);

            var result = await verifier.VerifyAsync(null, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSkipped, Is.True);
            Assert.That(_handler.CallCount, Is.Zero);
        }

        [Test]
        public async Task VerifyAsync_WhenBothKeysSetInDevelopment_CallsGoogle()
        {
            _handler.RespondWith(GoogleResponse(success: true, score: 0.9, action: Action, hostname: Hostname));
            var verifier = CreateVerifier(environmentName: Environments.Development);

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.IsSkipped, Is.False);
            Assert.That(_handler.CallCount, Is.EqualTo(1));
        }

        [Test]
        public async Task VerifyAsync_WhenResponseIsNotJson_ReturnsFailure()
        {
            _handler.RespondWith("<html>proxy error</html>");
            var verifier = CreateVerifier();

            var result = await verifier.VerifyAsync(Token, Action, Hostname, CancellationToken.None);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.FailureReason, Is.EqualTo("unavailable"));
        }

        private RecaptchaVerifier CreateVerifier(
            string? secretKey = "test-secret",
            string? siteKey = "test-site-key",
            string environmentName = "Production",
            Dictionary<string, string?>? extraSettings = null)
        {
            var settings = new Dictionary<string, string?>(extraSettings ?? new Dictionary<string, string?>())
            {
                [RecaptchaVerifier.SecretKeySetting] = secretKey,
                [RecaptchaVerifier.SiteKeySetting] = siteKey,
            };
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            var environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(environmentName);

            return new RecaptchaVerifier(new HttpClient(_handler), configuration, environment, NullLogger<RecaptchaVerifier>.Instance);
        }

        private static string GoogleResponse(bool success, double score, string action, string hostname)
        {
            return $$"""{"success":{{(success ? "true" : "false")}},"score":{{score.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"action":"{{action}}","hostname":"{{hostname}}"}""";
        }

        /// <summary>
        /// 取代真正的 HTTP 呼叫，回傳指定的回應或丟出例外，並記錄收到的請求
        /// </summary>
        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private Func<HttpResponseMessage> _respond = () => new HttpResponseMessage(HttpStatusCode.OK);

            public int CallCount { get; private set; }

            public Uri? RequestUri { get; private set; }

            public string? RequestBody { get; private set; }

            public void RespondWith(string json, HttpStatusCode statusCode = HttpStatusCode.OK)
            {
                _respond = () => new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            public void Throw(Exception exception)
            {
                _respond = () => throw exception;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                RequestUri = request.RequestUri;
                RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
                return _respond();
            }
        }
    }
}
