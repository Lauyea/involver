using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace DataAccess.Models.NovelModel
{
    public class Episode
    {
        public int EpisodeID { get; set; }

        [Required(ErrorMessage = "必須要有標題")]
        [StringLength(Parameters.SmallContentLength, ErrorMessage = "{0} 至少要有 {2} 到 {1} 個字元長度", MinimumLength = 2)]
        [Display(Name = "標題")]
        public required string Title { get; set; }

        public string? OwnerID { get; set; }

        [Required(ErrorMessage = "必須要有內容")]
        [StringLength(Parameters.ArticleLength, ErrorMessage = "{0} 最多只能有 {1} 個字元")]
        [Display(Name = "內容")]
        public required string Content { get; set; }

        [DataType(DataType.DateTime)]
        [Display(Name = "時間")]
        public DateTime UpdateTime { get; set; }

        /// <summary>
        /// 發布時間（UTC）：排定的發布時間（Issue #270），或立即發布當下的時間（Issue #294）。
        /// 還沒到這個時間的章節只有作者看得到，判斷方式見 <see cref="DataAccess.Services.EpisodePublishing"/>。
        /// #294 之前立即發布的章節原本是 null，已由 migration 以更新時間回填；查詢仍把 null 當成已發布
        /// </summary>
        [DataType(DataType.DateTime)]
        [Display(Name = "發布時間")]
        public DateTime? PublishAt { get; set; }

        /// <summary>
        /// 作者是否排定了發布時間（Issue #294）。<see cref="PublishAt"/> 從 #294 起立即發布也會有值，
        /// 「排程發布」要看這個欄位；#294 之前的資料由 migration 以當時的 <c>PublishAt IS NOT NULL</c> 回填
        /// </summary>
        public bool IsScheduled { get; set; }

        /// <summary>
        /// 排程處理完追蹤通知的時間（UTC，Issue #294 新增欄位、#295 讀寫）。沒有收件人也會寫入；null 代表還沒處理
        /// </summary>
        public DateTime? NotifiedAt { get; set; }

        /// <summary>
        /// 這一篇依哪次投票的結果寫成（Issue #301 規劃、#294 新增欄位）。null 代表不是依投票寫成
        /// （作者選了「不是依投票寫成」，或寫的時候沒有已經結束的投票可以選）。外鍵不連帶刪除：章節與投票都是軟刪除
        /// </summary>
        public int? BasedOnVotingID { get; set; }

        /// <summary>
        /// Reference navigation to 這一篇依據的投票
        /// </summary>
        public Voting? BasedOnVoting { get; set; }

        [Display(Name = "觀看數")]
        public int Views { get; set; }

        /// <summary>
        /// 是否有舉行投票
        /// </summary>
        public bool HasVoting { get; set; }

        /// <summary>
        /// 是否為最新章節
        /// </summary>
        public bool IsLast { get; set; }

        /// <summary>
        /// 軟刪除Tag
        /// </summary>
        public bool IsDeleted { get; set; } = false;

        /// <summary>
        /// 評論順序是否固定
        /// </summary>
        public bool IsCommentOrderFixed { get; set; } = true;

        /// <summary>
        /// FK to Novel
        /// </summary>
        public int NovelID { get; set; }
        /// <summary>
        /// Reference navigation to Novel
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// Collection navigation to Comments
        /// </summary>
        public ICollection<Comment>? Comments { get; set; }
        /// <summary>
        /// Collection navigation to Votings
        /// </summary>
        public ICollection<Voting>? Votings { get; set; }
    }
}