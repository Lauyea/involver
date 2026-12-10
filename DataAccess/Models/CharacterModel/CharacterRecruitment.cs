using System.ComponentModel.DataAnnotations;

using DataAccess.Common;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models.CharacterModel
{
    /// <summary>
    /// 支線的角色募集（Issue #340）：作者寫清楚需要什麼角色、世界有哪些限制，並自訂角色卡的欄位。
    /// 每部支線小說最多一個募集；只有系列的核心讀者能投稿
    /// </summary>
    public class CharacterRecruitment
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int CharacterRecruitmentId { get; set; }

        /// <summary>
        /// FK to 支線小說
        /// </summary>
        public int NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 支線小說
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// 需要什麼角色
        /// </summary>
        [Required]
        [StringLength(Parameters.RecruitmentTextLength)]
        public required string Needs { get; set; }

        /// <summary>
        /// 世界有哪些限制（選填）
        /// </summary>
        [StringLength(Parameters.RecruitmentTextLength)]
        public string? Constraints { get; set; }

        /// <summary>
        /// 角色卡的欄位，JSON 陣列（分組、名稱、短文字或長文字、提示文字）
        /// </summary>
        [Required]
        public required string FieldsJson { get; set; }

        /// <summary>
        /// 是否開放投稿
        /// </summary>
        public bool IsOpen { get; set; }

        /// <summary>
        /// 建立時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// 最後修改時間（UTC）
        /// </summary>
        public DateTime UpdatedAt { get; set; }

        /// <summary>
        /// 收到的投稿
        /// </summary>
        public ICollection<CharacterSubmission>? Submissions { get; set; }
    }
}
