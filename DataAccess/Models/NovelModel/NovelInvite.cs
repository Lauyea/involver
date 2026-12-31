using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace DataAccess.Models.NovelModel
{
    /// <summary>
    /// 作品目前有效的邀請連結（Issue #396），每部作品最多一個。沒有期限與次數上限；
    /// 重新產生或移除成員時換掉 <see cref="Token"/>，舊連結就失效
    /// </summary>
    public class NovelInvite
    {
        /// <summary>
        /// PK，也是 FK to 小說
        /// </summary>
        public int NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 小說
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// 連結裡的隨機代碼，拿到的人就能加入，只能給作者看
        /// </summary>
        [Required]
        [StringLength(Parameters.InviteTokenLength)]
        public required string Token { get; set; }

        /// <summary>
        /// 產生的時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }
    }
}
