using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace Involver.Models.ViewModels
{
    public class CreateVotingViewModel
    {
        public int EpisodeId { get; set; }

        /// <summary>
        /// 要放投票的評論（Issue #426）；null 是章節投票，顯示在正文後面
        /// </summary>
        public int? CommentId { get; set; }

        /// <summary>
        /// 投票標題；長度和資料庫欄位一致，超過時回 400 而不是讓資料庫截斷錯誤變成 500（Issue #403）
        /// </summary>
        [Required(ErrorMessage = "請填寫投票標題。")]
        [StringLength(Parameters.SmallContentLength, MinimumLength = 2, ErrorMessage = "投票標題要有 {2} 到 {1} 個字。")]
        public string Title { get; set; }
        public PolicyType Policy { get; set; }
        public LimitType Limit { get; set; }
        public int Threshold { get; set; }
        public int? NumberLimit { get; set; }
        public int? CoinLimit { get; set; }
        public DateTime? DeadLine { get; set; }
        public List<CreateOptionViewModel> Options { get; set; }
    }

    public class CreateOptionViewModel
    {
        /// <summary>
        /// 選項內容；空白的選項會被略過，所以這裡只檢查上限，至少 2 個字由 API 檢查（Issue #403）
        /// </summary>
        [StringLength(Parameters.VotingOptionContentLength, ErrorMessage = "每個選項最多 {1} 個字。")]
        public string Content { get; set; }
    }

    public class CastVoteViewModel
    {
        public int VotingId { get; set; }
        public int OptionId { get; set; }
    }
}
