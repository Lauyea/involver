using Microsoft.Extensions.Logging;

namespace InvolverRoutineWork.Common
{
    /// <summary>
    /// 排程工作需要分類或觸發警示的 Log 事件代碼。
    /// 範圍：1100～1199 排程（網站的代碼在 <c>Involver.Common.LogEventIds</c>，兩邊不重複）。
    /// </summary>
    public static class RoutineLogEventIds
    {
        /// <summary>
        /// 刪除過期的未驗證帳號，記錄刪除筆數
        /// </summary>
        public static readonly EventId UnconfirmedUsersPurged = new(1101, nameof(UnconfirmedUsersPurged));

        /// <summary>
        /// 符合條件的未驗證帳號超過單次上限，這次沒有刪除。需要人工確認條件是否正確
        /// </summary>
        public static readonly EventId UnconfirmedUserPurgeOverLimit = new(1102, nameof(UnconfirmedUserPurgeOverLimit));

        /// <summary>
        /// 未驗證帳號保留天數的設定值無效，改用預設值
        /// </summary>
        public static readonly EventId UnconfirmedUserRetentionInvalid = new(1103, nameof(UnconfirmedUserRetentionInvalid));

        /// <summary>
        /// 近期新帳號的未驗證比例偏高，可能是驗證信寄不出去或被擋下（Issue #259 的警示）
        /// </summary>
        public static readonly EventId UnconfirmedRatioHigh = new(1104, nameof(UnconfirmedRatioHigh));

        /// <summary>
        /// 刪除過期且已處理的重要事件，記錄刪除筆數
        /// </summary>
        public static readonly EventId ImportantEventsPurged = new(1105, nameof(ImportantEventsPurged));

        /// <summary>
        /// 刪除過期或已撤銷的小說試閱，記錄刪除筆數
        /// </summary>
        public static readonly EventId PreviewsPurged = new(1106, nameof(PreviewsPurged));

        /// <summary>
        /// 排程的某個步驟失敗（其他步驟繼續執行）
        /// </summary>
        public static readonly EventId StepFailed = new(1110, nameof(StepFailed));

        /// <summary>
        /// 排程整次執行失敗
        /// </summary>
        public static readonly EventId FunctionFailed = new(1111, nameof(FunctionFailed));

        /// <summary>
        /// 每日檢查發現可疑帳號或觀看集中的作品（Issue #327：短時間大量領成就獎勵、集中註冊、新帳號集中投票、未登入觀看集中），請到後台「可疑帳號」確認。
        /// 屬於安全性分類（1200～1299）；網站的 <c>Involver.Common.LogEventIds</c> 用到 1231，這裡從 1240 開始，兩邊不重複
        /// </summary>
        public static readonly EventId AbuseSuspectsFound = new(1240, nameof(AbuseSuspectsFound));
    }
}
