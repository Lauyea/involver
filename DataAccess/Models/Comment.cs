using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using DataAccess.Common;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models
{
    public class Comment
    {
        public int CommentID { get; set; }

        [Required(ErrorMessage = "必須要有內容")]
        [StringLength(Parameters.CommentLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "內容")]
        public required string Content { get; set; }

        [DataType(DataType.DateTime)]
        [Display(Name = "時間")]
        public DateTime UpdateTime { get; set; }

        public bool Block { get; set; }

        /// <summary>
        /// 這則留言擲了幾顆骰子（指令骰加介面擲骰）。大於 0 的留言不能編輯，顯示時保留系統骰標記。
        /// 舊留言由 migration 回填：指令骰只記 1 顆，介面擲骰照顆數記。
        /// </summary>
        public int DiceRolledCount { get; set; }

        /// <summary>
        /// 開放安價的截止時間（伺服器時間，和投票期限相同）。有值表示作者在這則留言開放了安價（Issue #403）
        /// </summary>
        [DataType(DataType.DateTime)]
        public DateTime? AnkaDeadline { get; set; }

        /// <summary>
        /// 安價抽選的時間。有值表示已經過濾並抽選，名單與結果不能再改
        /// </summary>
        [DataType(DataType.DateTime)]
        public DateTime? AnkaDrawnAt { get; set; }

        /// <summary>
        /// FK to Profile
        /// </summary>
        [Required]
        public required string ProfileID { get; set; }
        /// <summary>
        /// Reference navigation to Profile
        /// </summary>
        [ForeignKey("ProfileID")]
        public Profile? Profile { get; set; }

        /// <summary>
        /// FK to Novel
        /// </summary>
        public int? NovelID { get; set; }
        /// <summary>
        /// Reference navigation to Novel
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// FK to Episode
        /// </summary>
        public int? EpisodeID { get; set; }
        /// <summary>
        /// Reference navigation to Episode
        /// </summary>
        public Episode? Episode { get; set; }

        /// <summary>
        /// FK to Article
        /// </summary>
        public int? ArticleID { get; set; }
        /// <summary>
        /// Reference navigation to Article
        /// </summary>
        public Article? Article { get; set; }

        /// <summary>
        /// Collection navigation to Agrees
        /// </summary>
        public ICollection<Agree>? Agrees { get; set; }

        /// <summary>
        /// Collection navigation to Messages
        /// </summary>
        public ICollection<Message>? Messages { get; set; }

        /// <summary>
        /// Collection navigation to Dices
        /// </summary>
        public ICollection<Dice>? Dices { get; set; }

        /// <summary>
        /// 作者放在這則評論裡的投票，一則評論最多一場（Issue #426）；沒有時為 null
        /// </summary>
        public Voting? Voting { get; set; }
    }
}