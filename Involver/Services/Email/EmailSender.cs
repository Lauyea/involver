using Involver.Common;

using Microsoft.Extensions.Options;

using SendGrid;
using SendGrid.Helpers.Mail;

namespace Involver.Services.Email;

/// <summary>
/// 用 SendGrid 寄信。會檢查 SendGrid 的回應：SDK 遇到 4xx/5xx 不會丟例外，不檢查就不會知道寄信失敗。
/// </summary>
/// <param name="options">寄信設定（寄件地址、寄件人名稱）</param>
/// <param name="environment">執行環境；開發環境沒有 API Key 時，信件改存成本機檔案</param>
/// <param name="logger">記錄寄信失敗</param>
/// <param name="sendGridClient">SendGrid 用戶端；沒有設定 <c>SendGridKey</c> 時不會註冊，這裡會是 <c>null</c></param>
public class EmailSender(
    IOptions<AuthMessageSenderOptions> options,
    IHostEnvironment environment,
    ILogger<EmailSender> logger,
    ISendGridClient sendGridClient = null) : IEmailDeliveryService
{
    /// <inheritdoc />
    public async Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (sendGridClient is null)
        {
            if (environment.IsDevelopment())
            {
                await SaveForDevelopmentAsync(message, cancellationToken);
                return true;
            }

            logger.LogError(LogEventIds.EmailSendFailed, "Email \"{Subject}\" was not sent: SendGridKey is not configured.", message.Subject);
            return false;
        }

        var settings = options.Value;
        var sendGridMessage = new SendGridMessage
        {
            From = new EmailAddress(settings.SenderAddress, settings.SenderName),
            Subject = message.Subject,
            PlainTextContent = message.TextBody,
            HtmlContent = message.HtmlBody,
        };
        sendGridMessage.AddTo(new EmailAddress(message.To));

        // 交易信不追蹤點擊與開信：點擊追蹤會改寫驗證連結，開信追蹤會插入追蹤圖片，隱私權政策也沒有提到
        sendGridMessage.SetClickTracking(false, false);
        sendGridMessage.SetOpenTracking(false);

        try
        {
            var response = await sendGridClient.SendEmailAsync(sendGridMessage, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            var body = response.Body is null ? string.Empty : await response.Body.ReadAsStringAsync(cancellationToken);
            logger.LogError(
                LogEventIds.EmailSendFailed,
                "SendGrid rejected email \"{Subject}\" to {RecipientDomain}: {StatusCode} {ResponseBody}",
                message.Subject,
                GetDomain(message.To),
                (int)response.StatusCode,
                body);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(LogEventIds.EmailSendFailed, ex, "Could not reach SendGrid to send email \"{Subject}\" to {RecipientDomain}.", message.Subject, GetDomain(message.To));
            return false;
        }
    }

    /// <summary>
    /// 開發環境沒有 API Key 時，把信存成 HTML 檔並在 log 印出純文字內容（含連結），方便在本機點驗證連結。
    /// </summary>
    /// <param name="message">要寄的信</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task SaveForDevelopmentAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "involver-emails");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.html");
        await File.WriteAllTextAsync(path, message.HtmlBody, cancellationToken);

        logger.LogWarning(
            "[DEV] SendGridKey is not configured, email was not sent. Subject: {Subject}; To: {To}; HTML: {Path}{NewLine}{TextBody}",
            message.Subject,
            message.To,
            path,
            Environment.NewLine,
            message.TextBody);
    }

    /// <summary>
    /// 只取收件地址的網域寫進 log，不記錄完整的 Email。
    /// </summary>
    /// <param name="email">收件地址</param>
    /// <returns>網域，例如 <c>gmail.com</c></returns>
    private static string GetDomain(string email)
    {
        var at = email?.LastIndexOf('@') ?? -1;
        return at >= 0 ? email[(at + 1)..] : "(unknown)";
    }
}
