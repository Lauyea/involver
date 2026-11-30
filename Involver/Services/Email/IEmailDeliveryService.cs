namespace Involver.Services.Email;

/// <summary>
/// 實際把信寄出去的服務（目前是 SendGrid）。
/// </summary>
public interface IEmailDeliveryService
{
    /// <summary>
    /// 寄出一封信。失敗時會用 <see cref="Involver.Common.LogEventIds.EmailSendFailed"/> 寫 Error log。
    /// </summary>
    /// <param name="message">要寄的信</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>SendGrid 接受這封信時為 <c>true</c>；失敗時為 <c>false</c></returns>
    Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
