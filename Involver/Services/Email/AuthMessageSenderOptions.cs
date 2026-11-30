namespace Involver.Services.Email;

/// <summary>
/// SendGrid 寄信設定。正式環境放在 Key Vault，本機用 user-secrets。
/// </summary>
public class AuthMessageSenderOptions
{
    /// <summary>
    /// 沒有設定寄件地址時使用的地址。
    /// </summary>
    public const string DefaultSenderAddress = "service@involver.tw";

    /// <summary>
    /// 沒有設定寄件人名稱時使用的名稱。
    /// </summary>
    public const string DefaultSenderName = "Involver";

    /// <summary>
    /// 寄件人顯示名稱（Key Vault：<c>SendGridUser</c>）。
    /// </summary>
    public string SendGridUser { get; set; }

    /// <summary>
    /// SendGrid API Key，只需要 Mail Send 權限（Key Vault：<c>SendGridKey</c>）。
    /// </summary>
    public string SendGridKey { get; set; }

    /// <summary>
    /// 寄件地址，網域要在 SendGrid 完成 Domain Authentication（Key Vault：<c>SendGridSenderAddress</c>）。
    /// 也是信件頁尾給使用者聯絡用的地址。
    /// </summary>
    public string SendGridSenderAddress { get; set; }

    /// <summary>
    /// 實際使用的寄件地址。
    /// </summary>
    public string SenderAddress => string.IsNullOrWhiteSpace(SendGridSenderAddress) ? DefaultSenderAddress : SendGridSenderAddress;

    /// <summary>
    /// 實際使用的寄件人名稱。
    /// </summary>
    public string SenderName => string.IsNullOrWhiteSpace(SendGridUser) ? DefaultSenderName : SendGridUser;
}
