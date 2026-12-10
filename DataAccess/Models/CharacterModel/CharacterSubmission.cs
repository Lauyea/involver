using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace DataAccess.Models.CharacterModel
{
    /// <summary>
    /// 核心讀者投稿的角色（Issue #340）。只有作者與投稿人看得到，內容存檔前用 CustomHtmlSanitizer 消毒，不收 In 幣
    /// </summary>
    public class CharacterSubmission
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int CharacterSubmissionId { get; set; }

        /// <summary>
        /// FK to 角色募集
        /// </summary>
        public int CharacterRecruitmentId { get; set; }

        /// <summary>
        /// Reference navigation to 角色募集
        /// </summary>
        public CharacterRecruitment? Recruitment { get; set; }

        /// <summary>
        /// FK to 投稿人
        /// </summary>
        [Required]
        [MaxLength(450)]
        public required string ProfileId { get; set; }

        /// <summary>
        /// Reference navigation to 投稿人
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// 角色名稱
        /// </summary>
        [Required]
        [StringLength(Parameters.CharacterNameLength)]
        public required string CharacterName { get; set; }

        /// <summary>
        /// 角色卡各欄位的內容，JSON 陣列。連同欄位的分組與名稱一起存，作者之後修改欄位也不影響已送出的投稿
        /// </summary>
        [Required]
        public required string ValuesJson { get; set; }

        /// <summary>
        /// 審閱狀態
        /// </summary>
        public CharacterSubmissionStatus Status { get; set; }

        /// <summary>
        /// 作者採用或退回時給投稿人的話（選填）
        /// </summary>
        [StringLength(Parameters.ReviewNoteLength)]
        public string? ReviewNote { get; set; }

        /// <summary>
        /// 投稿時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// 採用或退回的時間（UTC）
        /// </summary>
        public DateTime? ReviewedAt { get; set; }

        /// <summary>
        /// 角色出場的章節
        /// </summary>
        public ICollection<EpisodeCharacter>? Appearances { get; set; }
    }
}
