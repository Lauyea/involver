namespace Involver.Common;

/// <summary>
/// 需要分類或觸發警示的 Log 事件代碼。
/// 範圍：1000～1099 寄信；1100～1199 排程（定義在 <c>InvolverRoutineWork.Common.RoutineLogEventIds</c>）。
/// 之後 #259 會沿用並加上其他分類（資料庫、金流、安全性等）。
/// </summary>
public static class LogEventIds
{
    /// <summary>
    /// 寄信失敗：SendGrid 回傳錯誤、連不上 SendGrid，或正式環境沒有設定 API Key。
    /// </summary>
    public static readonly EventId EmailSendFailed = new(1001, nameof(EmailSendFailed));
}
