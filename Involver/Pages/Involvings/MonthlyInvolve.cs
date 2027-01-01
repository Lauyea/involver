namespace Involver.Pages.Involvings;

/// <summary>
/// 每月 Involve 的開關。只有第一次會扣款，還沒有每月續扣的排程，所以先不開放新的每月 Involve；
/// 已經設定的紀錄保留，也可以取消。做好續扣之前不要打開
/// </summary>
public static class MonthlyInvolve
{
    /// <summary>
    /// 設定值名稱（App Service 的應用程式設定寫成 <c>Involve__MonthlyEnabled</c>）；沒有設定時不開放
    /// </summary>
    public const string EnabledConfigKey = "Involve:MonthlyEnabled";

    /// <summary>
    /// 不開放時，直接送出表單（例如停用前就打開的頁面）看到的訊息
    /// </summary>
    public const string ClosedMessage = "Error: 目前沒有開放每月 Involve，沒有扣款";

    /// <summary>
    /// 是不是開放新的每月 Involve
    /// </summary>
    /// <param name="configuration">網站設定</param>
    /// <returns>開放時為 true</returns>
    public static bool IsEnabled(IConfiguration configuration) => configuration.GetValue<bool>(EnabledConfigKey);
}
