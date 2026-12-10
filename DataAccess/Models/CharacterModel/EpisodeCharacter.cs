using DataAccess.Models.NovelModel;

namespace DataAccess.Models.CharacterModel
{
    /// <summary>
    /// 採用的投稿角色在哪一章出場（Issue #340）。章節頁會標明原創者
    /// </summary>
    public class EpisodeCharacter
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int EpisodeCharacterId { get; set; }

        /// <summary>
        /// FK to 章節
        /// </summary>
        public int EpisodeId { get; set; }

        /// <summary>
        /// Reference navigation to 章節
        /// </summary>
        public Episode? Episode { get; set; }

        /// <summary>
        /// FK to 投稿角色
        /// </summary>
        public int CharacterSubmissionId { get; set; }

        /// <summary>
        /// Reference navigation to 投稿角色
        /// </summary>
        public CharacterSubmission? Submission { get; set; }

        /// <summary>
        /// 標記的時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }
    }
}
