using System.ComponentModel.DataAnnotations;

using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models.ContentListModel
{
    /// <summary>
    /// 喜歡一部作品（Issue #286）。和留言的 <see cref="Agree"/>（認同）意思不同，也不存成清單項目。
    /// <see cref="ArticleId"/> 與 <see cref="NovelId"/> 剛好一個有值
    /// </summary>
    public class ContentLike
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int ContentLikeId { get; set; }

        /// <summary>
        /// FK to 按喜歡的會員
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 按喜歡的會員
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// FK to 文章
        /// </summary>
        public int? ArticleId { get; set; }

        /// <summary>
        /// Reference navigation to 文章
        /// </summary>
        public Article? Article { get; set; }

        /// <summary>
        /// FK to 小說
        /// </summary>
        public int? NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 小說
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// 按喜歡的時間
        /// </summary>
        public DateTime CreateTime { get; set; }
    }
}
