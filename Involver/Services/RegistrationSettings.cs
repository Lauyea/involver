namespace Involver.Services;

/// <summary>
/// 是否開放註冊新帳號的設定。關閉時，一般註冊與外部登入（Google、Facebook）都不能建立新帳號，已有帳號的使用者照常登入。
/// </summary>
public static class RegistrationSettings
{
    /// <summary>
    /// 設定鍵名稱。App Service 的應用程式設定要寫成 <c>Registration__Enabled</c>。
    /// </summary>
    public const string EnabledKey = "Registration:Enabled";

    /// <summary>
    /// 目前是否開放註冊。沒有設定時視為關閉。
    /// </summary>
    /// <param name="configuration">網站設定</param>
    /// <returns>開放註冊時為 <c>true</c></returns>
    public static bool IsOpen(IConfiguration configuration)
    {
        return configuration.GetValue<bool>(EnabledKey);
    }
}
