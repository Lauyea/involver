using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.Monitoring
{
    /// <summary>
    /// 排程步驟在某個週期已經完成的紀錄，和步驟的寫入放在同一個交易。
    /// 只給無法從既有資料判斷「這個週期做過沒有」的步驟使用（目前是每月把月累計歸零）；
    /// 每日快照看 DailySiteStats，任務重置與創作者收入結算看流水帳，月結看 CoinMonthlyBalances。
    /// </summary>
    public class RoutineWorkRun
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// 步驟名稱，例如 ResetNovelMonthlyCoins
        /// </summary>
        [Required]
        [StringLength(64)]
        public required string Step { get; set; }

        /// <summary>
        /// 週期的第一天；每月的步驟是該月 1 日
        /// </summary>
        public DateOnly Period { get; set; }

        /// <summary>
        /// 完成時間（UTC）
        /// </summary>
        public DateTime CompletedAt { get; set; }
    }
}
