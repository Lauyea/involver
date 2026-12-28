namespace Involver.Common;

/// <summary>
/// 需要分類或觸發警示的 Log 事件代碼。範圍與分類的對照在 <see cref="DataAccess.Services.ImportantEventIds"/>：
/// 1000～1099 寄信；1100～1199 排程（定義在 <c>InvolverRoutineWork.Common.RoutineLogEventIds</c>）；
/// 1200～1299 安全性；1300～1399 資料庫；1400～1499 金流；1500～1599 站內連結。
/// Warning 以上而且在這些範圍內的 Log 會寫進重要事件；Azure Monitor 的警示用
/// <c>customDimensions.EventId</c> 查詢（見 docs/azure-alerts.md）。
/// </summary>
public static class LogEventIds
{
    /// <summary>
    /// 寄信失敗：SendGrid 回傳錯誤、連不上 SendGrid，或正式環境沒有設定 API Key。
    /// </summary>
    public static readonly EventId EmailSendFailed = new(1001, nameof(EmailSendFailed));

    /// <summary>
    /// reCAPTCHA 沒有通過（分數太低、token 錯誤或缺少），可能是機器人
    /// </summary>
    public static readonly EventId RecaptchaFailed = new(1201, nameof(RecaptchaFailed));

    /// <summary>
    /// 無法驗證 reCAPTCHA：Google 沒有回應，或正式環境沒有設定密鑰
    /// </summary>
    public static readonly EventId RecaptchaUnavailable = new(1202, nameof(RecaptchaUnavailable));

    /// <summary>
    /// 超過送出次數限制（HTTP 429）
    /// </summary>
    public static readonly EventId RateLimitExceeded = new(1210, nameof(RateLimitExceeded));

    /// <summary>
    /// 暫停註冊期間收到註冊（一般註冊或外部登入）。表單不會顯示，送出的多半是機器人
    /// </summary>
    public static readonly EventId RegistrationClosedRejected = new(1220, nameof(RegistrationClosedRejected));

    /// <summary>
    /// 帳號或密碼錯誤。等級是 Information，不寫進重要事件，只用來在 Azure Monitor 偵測暴增
    /// </summary>
    public static readonly EventId LoginFailed = new(1230, nameof(LoginFailed));

    /// <summary>
    /// 帳號被鎖定
    /// </summary>
    public static readonly EventId AccountLockedOut = new(1231, nameof(AccountLockedOut));

    /// <summary>
    /// 小說試閱的總量達到上限，暫停建立。確認是不是有人大量建立，必要時清除或調高 <c>Preview:MaxTotalMegabytes</c>
    /// </summary>
    public static readonly EventId PreviewStorageFull = new(1301, nameof(PreviewStorageFull));

    /// <summary>
    /// 站內連結壞掉：從本站頁面連過來的 request 回 404
    /// </summary>
    public static readonly EventId BrokenInternalLink = new(1501, nameof(BrokenInternalLink));
}
