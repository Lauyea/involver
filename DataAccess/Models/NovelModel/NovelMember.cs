using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.NovelModel
{
    /// <summary>
    /// 作品的成員（Issue #396）：用邀請連結加入。退出或被作者移除時刪除這一列，舊留言保留。作者本人不在名單裡
    /// </summary>
    public class NovelMember
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int NovelMemberId { get; set; }

        /// <summary>
        /// FK to 小說
        /// </summary>
        public int NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 小說
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// FK to 成員
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 成員
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// 加入的時間（UTC）
        /// </summary>
        public DateTime JoinedAt { get; set; }
    }
}
