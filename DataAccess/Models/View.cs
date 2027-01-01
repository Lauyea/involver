using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models
{
    public class View
    {
        [Key]
        public int Id { get; set; }

        /// <summary>
        /// FK to Article
        /// </summary>
        public int? ArticleId { get; set; }
        /// <summary>
        /// Refer to Article
        /// </summary>
        [ForeignKey("ArticleId")]
        public virtual Article? Article { get; set; }

        /// <summary>
        /// FK to Novel
        /// </summary>
        public int? NovelId { get; set; }
        /// <summary>
        /// Refer to Novel
        /// </summary>
        [ForeignKey("NovelId")]
        public virtual Novel? Novel { get; set; }

        /// <summary>
        /// 會員 ID；未登入時為 null
        /// </summary>
        public string? UserId { get; set; }

        /// <summary>
        /// 工作階段識別碼（ViewSession cookie），一律是 36 字的 GUID（格式 D）；部分舊紀錄沒有，為 null
        /// </summary>
        public string? SessionId { get; set; }

        /// <summary>
        /// 觀看時間（伺服器本地時間）
        /// </summary>
        public DateTime CreateTime { get; set; }
    }
}