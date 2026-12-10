using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models
{
    /// <summary>
    /// 系列的核心讀者（Issue #340）：作者從候選名單勾選後直接成為核心讀者，不需要讀者接受。
    /// 作者撤銷時刪除這一列；已送出的投稿與提案不受影響，仍由作者照常處理
    /// </summary>
    public class CoreReader
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int CoreReaderId { get; set; }

        /// <summary>
        /// FK to 系列
        /// </summary>
        public int SeriesId { get; set; }

        /// <summary>
        /// Reference navigation to 系列
        /// </summary>
        public Series? Series { get; set; }

        /// <summary>
        /// FK to 讀者
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 讀者
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// 成為核心讀者的時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }
    }
}
