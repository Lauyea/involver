using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection.Metadata;

using DataAccess.Common;

namespace DataAccess.Models
{
    public class Message
    {
        public int MessageID { get; set; }

        [Required(ErrorMessage = "必須要有內容")]
        [StringLength(Parameters.MessageLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "留言內容")]
        public required string Content { get; set; }

        [DataType(DataType.DateTime)]
        [Display(Name = "時間")]
        public DateTime UpdateTime { get; set; }

        public bool Block { get; set; }

        /// <summary>
        /// 讀者把這則回覆標記為安價（Issue #403）。同一則留言底下，每位讀者只能有一則
        /// </summary>
        public bool IsAnka { get; set; }

        /// <summary>
        /// 作者抽選時是否採用這則安價；還沒抽選時為 null
        /// </summary>
        public bool? IsAnkaAdopted { get; set; }

        /// <summary>
        /// 沒有採用的理由，作者可以不填
        /// </summary>
        [StringLength(Parameters.AnkaRejectReasonLength)]
        public string? AnkaRejectReason { get; set; }

        /// <summary>
        /// 這則安價是否被擲骰抽中
        /// </summary>
        public bool IsAnkaDrawn { get; set; }

        /// <summary>
        /// FK to Comment
        /// </summary>
        public int CommentID { get; set; }
        /// <summary>
        /// Reference navigation to Comment
        /// </summary>
        public Comment? Comment { get; set; }

        /// <summary>
        /// FK to Profile
        /// </summary>
        // Delete Profile then Set NULL
        // 當初可能是為了保留Message，才設定成nullable的
        public string? ProfileID { get; set; }
        /// <summary>
        /// Reference navigation to Profile
        /// </summary>
        [ForeignKey("ProfileID")]
        public Profile? Profile { get; set; }

        public ICollection<Agree>? Agrees { get; set; }
    }
}