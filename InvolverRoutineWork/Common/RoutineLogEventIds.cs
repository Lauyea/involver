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
    }
}
