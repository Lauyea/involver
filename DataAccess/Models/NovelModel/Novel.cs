using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using DataAccess.Common;

namespace DataAccess.Models.NovelModel
{
    public class Novel
    {
        public int NovelID { get; set; }

        [Required(ErrorMessage = "必須要有標題")]
        [StringLength(Parameters.ArticleTitleLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 2)]
        [Display(Name = "標題")]
        public required string Title { get; set; }

        [Required(ErrorMessage = "必須要有介紹內容")]
        [StringLength(Parameters.NovelIntroLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 8)]
        [Display(Name = "介紹")]
        public required string Introduction { get; set; }

        [DataType(DataType.ImageUrl)]
        [Display(Name = "主題圖片網址")]
        [StringLength(Parameters.ImageUrlLength)]
        public string? ImageUrl { get; set; }

        [DataType(DataType.DateTime)]
        [Display(Name = "創建時間")]
        public DateTime CreateTime { get; set; }

        [DataType(DataType.DateTime)]
        [Display(Name = "更新時間")]
        public DateTime UpdateTime { get; set; }


        [Column(TypeName = "money")]
        [DisplayFormat(DataFormatString = "{0:N0}")]
        public decimal TotalCoins { get; set; }


        [Column(TypeName = "money")]
        [DisplayFormat(DataFormatString = "{0:N0}")]
        public decimal MonthlyCoins { get; set; }

        [Display(Name = "付費限定")]
        public bool PrimeRead { get; set; }

        [Display(Name = "完結")]
        public bool End { get; set; }

        [Display(Name = "總觀看數")]
        public int TotalViews { get; set; }

        /// <summary>
        /// 管理者的違規封鎖；作者自己設的私人房間用 <see cref="Visibility"/>，兩者互不影響
        /// </summary>
        [Display(Name = "封鎖")]
        public bool Block { get; set; }

        /// <summary>
        /// 誰能看（Issue #396）。條件由 <see cref="Services.ContentVisibility"/> 統一判斷
        /// </summary>
        [Display(Name = "誰能看")]
        public NovelVisibility Visibility { get; set; } = NovelVisibility.Public;

        /// <summary>
        /// 誰能發言：評論、回覆與安價（Issue #396）。只有成員能看時，一定也只有成員能發言
        /// </summary>
        [Display(Name = "誰能發言")]
        public NovelCommentPolicy CommentPolicy { get; set; } = NovelCommentPolicy.Everyone;

        public int DailyView { get; set; }

        /// <summary>
        /// 軟刪除Tag
        /// </summary>
        public bool IsDeleted { get; set; } = false;

        /// <summary>
        /// 評論順序是否固定
        /// </summary>
        public bool IsCommentOrderFixed { get; set; } = false;

        /// <summary>
        /// FK to ProfileID
        /// </summary>
        [Required]
        public required string ProfileID { get; set; }
        /// <summary>
        /// Reference navigation to Profile
        /// </summary>
        [ForeignKey("ProfileID")]
        [InverseProperty("Novels")]
        public Profile? Profile { get; set; }

        /// <summary>
        /// FK to 系列（Issue #241）；一部小說最多屬於一個系列
        /// </summary>
        public int? SeriesId { get; set; }

        /// <summary>
        /// Reference navigation to 系列
        /// </summary>
        public Series? Series { get; set; }

        /// <summary>
        /// 前作（Issue #241）：這部小說接在哪一部後面。一部小說最多只有一部續作
        /// </summary>
        public int? PrequelNovelId { get; set; }

        /// <summary>
        /// Reference navigation to 前作
        /// </summary>
        public Novel? PrequelNovel { get; set; }

        /// <summary>
        /// 在系列裡的定位（Issue #340）：主線、正典支線、IF／番外。不在系列裡的小說不顯示
        /// </summary>
        [Display(Name = "定位")]
        public NovelSeriesRole SeriesRole { get; set; } = NovelSeriesRole.MainLine;

        /// <summary>
        /// 支線的狀態（Issue #340）：招募中、進行中、已完結。只有定位是支線時才顯示
        /// </summary>
        [Display(Name = "支線狀態")]
        public SideStoryStatus SideStoryStatus { get; set; } = SideStoryStatus.InProgress;

        /// <summary>
        /// 支線掛在主線的哪一章之後（Issue #340），也是「建議先讀到」的章節；選填。
        /// 只有指定章節的支線才會列在主線章節末尾。主線章節刪除時由程式設回 null，保留 <see cref="AnchorNote"/>
        /// </summary>
        public int? AnchorEpisodeID { get; set; }

        /// <summary>
        /// Reference navigation to 支線掛的主線章節
        /// </summary>
        public Episode? AnchorEpisode { get; set; }

        /// <summary>
        /// 支線發生的時間點的文字說明（Issue #340），例如「第一部結束後三年」；選填
        /// </summary>
        [StringLength(Parameters.AnchorNoteLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "時間點說明")]
        public string? AnchorNote { get; set; }

        /// <summary>
        /// Collection navigation to Episodes
        /// </summary>
        public ICollection<Episode>? Episodes { get; set; }

        /// <summary>
        /// Collection navigation to Comments
        /// </summary>
        public ICollection<Comment>? Comments { get; set; }

        /// <summary>
        /// Collection navigation to Involvers
        /// </summary>
        public ICollection<Involving>? Involvers { get; set; }

        /// <summary>
        /// Collection navigation to Follows
        /// </summary>
        public ICollection<Follow>? Follows { get; set; }

        /// <summary>
        /// 成員（Issue #396）；不含作者
        /// </summary>
        public ICollection<NovelMember>? Members { get; set; }

        /// <summary>
        /// Collection navigation to Tags（透過 NovelTaggings 關聯表）
        /// </summary>
        public ICollection<Tag>? Tags { get; set; }

        /// <summary>
        /// Collection navigation to Views
        /// </summary>
        public ICollection<View>? Views { get; set; }

        /// <summary>
        /// Collection navigation to Viewers
        /// </summary>
        public ICollection<Profile>? Viewers { get; set; }
        /// <summary>
        /// Many-to-many join table for novel and viewers
        /// </summary>
        public List<NovelViewer>? NovelViewers { get; set; }
    }
}