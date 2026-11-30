namespace Involver.Services.Email;

/// <summary>
/// 要寄出的一封信。
/// </summary>
/// <param name="To">收件地址</param>
/// <param name="Subject">主旨</param>
/// <param name="HtmlBody">HTML 內容</param>
/// <param name="TextBody">純文字內容，給不顯示 HTML 的收信軟體</param>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);
