using System.ComponentModel.DataAnnotations;

using DataAccess.Common;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models
{
    /// <summary>
    /// 系列（Issue #241）：作者把屬於同一個世界或主題的文章與小說歸在一起，例如「中土世界」。
    /// 系列不代表閱讀順序；要依序閱讀的作品用前作（<see cref="Article.PrequelArticleId"/>、<see cref="Novel.PrequelNovelId"/>）串起來。
    /// </summary>
    public class Series
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int SeriesId { get; set; }

        /// <summary>
        /// FK to 作者
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 作者
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// 系列名稱
        /// </summary>
        [Required(ErrorMessage = "必須要有系列名稱")]
        [StringLength(Parameters.ArticleTitleLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 2)]
        [Display(Name = "系列名稱")]
        public required string Title { get; set; }

        /// <summary>
        /// 系列說明（純文字）
        /// </summary>
        [StringLength(Parameters.SeriesDescriptionLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "說明")]
        public string? Description { get; set; }

        /// <summary>
        /// 建立時間
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 更新時間
        /// </summary>
        public DateTime UpdateTime { get; set; }

        /// <summary>
        /// 軟刪除
        /// </summary>
        public bool IsDeleted { get; set; }

        /// <summary>
        /// 系列的角色卡格式（Issue #340），JSON 陣列（分組、名稱、短文字或長文字、提示文字）。
        /// 同一個系列的角色募集都用這一份；null 時用預設範本
        /// </summary>
        public string? CharacterCardFieldsJson { get; set; }

        /// <summary>
        /// 角色卡格式最後修改的時間（UTC）。讀者送出投稿時用來確認格式沒有變動；沒有改過時為 null
        /// </summary>
        public DateTime? CharacterCardUpdatedAt { get; set; }

        /// <summary>
        /// Collection navigation to 系列中的文章
        /// </summary>
        public ICollection<Article>? Articles { get; set; }

        /// <summary>
        /// Collection navigation to 系列中的小說
        /// </summary>
        public ICollection<Novel>? Novels { get; set; }
    }
}
