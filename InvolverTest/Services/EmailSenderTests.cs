using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Involver.Services.Email;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using NUnit.Framework;

using SendGrid;
using SendGrid.Helpers.Mail;

namespace InvolverTest.Services
{
    [TestFixture]
    public class EmailSenderTests
    {
        private static readonly EmailMessage Message = new(
            "reader@example.com",
            "驗證你的 Involver 電子郵件",
            "<p>請點<a href=\"https://involver.tw/confirm\">這裡</a></p>",
            "驗證電子郵件：\nhttps://involver.tw/confirm");

        private ISendGridClient _client = null!;
        private SendGridMessage? _sent;

        [SetUp]
        public void SetUp()
        {
            _sent = null;
            _client = Substitute.For<ISendGridClient>();
            _client.SendEmailAsync(Arg.Do<SendGridMessage>(m => _sent = m), Arg.Any<CancellationToken>())
                .Returns(new Response(HttpStatusCode.Accepted, null, null));
        }

        [Test]
        public async Task SendAsync_WhenSendGridAccepts_ReturnsTrue()
        {
            var sender = CreateSender(_client);

            var result = await sender.SendAsync(Message);

            Assert.That(result, Is.True);
            Assert.That(_sent, Is.Not.Null);
            Assert.That(_sent!.From.Email, Is.EqualTo("noreply@example.com"));
            Assert.That(_sent.From.Name, Is.EqualTo("Involver 測試"));
            Assert.That(_sent.Personalizations[0].Tos[0].Email, Is.EqualTo(Message.To));
            Assert.That(_sent.Subject, Is.EqualTo(Message.Subject));
        }

        [Test]
        public async Task SendAsync_Always_SendsSeparatePlainTextAndHtml()
        {
            await CreateSender(_client).SendAsync(Message);

            Assert.That(_sent!.PlainTextContent, Is.EqualTo(Message.TextBody));
            Assert.That(_sent.HtmlContent, Is.EqualTo(Message.HtmlBody));
        }

        [Test]
        public async Task SendAsync_Always_DisablesClickAndOpenTracking()
        {
            await CreateSender(_client).SendAsync(Message);

            Assert.That(_sent!.TrackingSettings.ClickTracking.Enable, Is.False);
            Assert.That(_sent.TrackingSettings.OpenTracking.Enable, Is.False);
        }

        [Test]
        public async Task SendAsync_WhenSenderAddressNotConfigured_UsesDefaultAddress()
        {
            var sender = CreateSender(_client, senderAddress: null, senderName: null);

            await sender.SendAsync(Message);

            Assert.That(_sent!.From.Email, Is.EqualTo(AuthMessageSenderOptions.DefaultSenderAddress));
            Assert.That(_sent.From.Name, Is.EqualTo(AuthMessageSenderOptions.DefaultSenderName));
        }

        [Test]
        public async Task SendAsync_WhenSendGridRejects_ReturnsFalse()
        {
            _client.SendEmailAsync(Arg.Any<SendGridMessage>(), Arg.Any<CancellationToken>())
                .Returns(new Response(HttpStatusCode.Forbidden, new StringContent("""{"errors":[{"message":"forbidden"}]}"""), null));

            var result = await CreateSender(_client).SendAsync(Message);

            Assert.That(result, Is.False);
        }

        [Test]
        public async Task SendAsync_WhenSendGridUnreachable_ReturnsFalse()
        {
            _client.SendEmailAsync(Arg.Any<SendGridMessage>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new HttpRequestException("connection refused"));

            var result = await CreateSender(_client).SendAsync(Message);

            Assert.That(result, Is.False);
        }

        [Test]
        public async Task SendAsync_WhenApiKeyMissingInProduction_ReturnsFalse()
        {
            var result = await CreateSender(client: null).SendAsync(Message);

            Assert.That(result, Is.False);
        }

        private static EmailSender CreateSender(ISendGridClient? client, string? senderAddress = "noreply@example.com", string? senderName = "Involver 測試")
        {
            var options = Options.Create(new AuthMessageSenderOptions
            {
                SendGridSenderAddress = senderAddress,
                SendGridUser = senderName,
            });

            var environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(Environments.Production);

            return new EmailSender(options, environment, NullLogger<EmailSender>.Instance, client!);
        }
    }
}
