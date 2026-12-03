using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace DataAccess.Models.ContentListModel
{
    /// <summary>
    /// 清單（Issue #286）：讀者自己整理的文章與小說，可以放任何人的作品。
    /// 和系列（<see cref="Series"/>）不同，系列是作者把自己的作品歸在一起。
    /// </summary>
    public class ContentList
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int ContentListId { get; set; }

        /// <summary>
        /// FK to 擁有者
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 擁有者
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// 種類：稍後觀看或自訂清單
        /// </summary>
        public ContentListKind Kind { get; set; }

        /// <summary>
        /// 公開設定；稍後觀看固定私人
        /// </summary>
        public ContentListVisibility Visibility { get; set; }

        /// <summary>
        /// 清單名稱；稍後觀看由系統填入
        /// </summary>
        [Required(ErrorMessage = "必須要有清單名稱")]
        [StringLength(Parameters.ArticleTitleLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "清單名稱")]
        public required string Title { get; set; }

        /// <summary>
        /// 清單說明（純文字）
        /// </summary>
        [StringLength(Parameters.ContentListDescriptionLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "說明")]
        public string? Description { get; set; }

        /// <summary>
        /// 建立時間
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 更新時間（改名稱、加入、移出、調整順序）。已刪除的清單不能再修改，這個欄位就是刪除時間
        /// </summary>
        public DateTime UpdateTime { get; set; }

        /// <summary>
        /// 軟刪除。刪除時保留清單裡的作品，在 <see cref="Parameters.ContentListRestoreDays"/> 天內可以復原
        /// </summary>
        public bool IsDeleted { get; set; }

        /// <summary>
        /// Collection navigation to 清單裡的作品
        /// </summary>
        public ICollection<ContentListItem>? Items { get; set; }
    }
}
