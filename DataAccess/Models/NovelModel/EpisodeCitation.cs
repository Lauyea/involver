namespace DataAccess.Models.NovelModel
{
    /// <summary>
    /// 主線章節引用正典支線的結果（Issue #340 影響回流）：引用一場已結束的投票，或整條支線，兩者只會有一個。
    /// 和「依這場投票寫成」的下一集標記（<see cref="Episode.BasedOnVotingID"/>）串起來，讓讀者在「我的參與」看到
    /// 「寫進了支線第 N 集 → 主線第 M 章引用了這個結果」
    /// </summary>
    public class EpisodeCitation
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int EpisodeCitationId { get; set; }

        /// <summary>
        /// FK to 引用結果的主線章節
        /// </summary>
        public int EpisodeId { get; set; }

        /// <summary>
        /// Reference navigation to 引用結果的主線章節
        /// </summary>
        public Episode? Episode { get; set; }

        /// <summary>
        /// FK to 被引用的投票；引用整條支線時為 null
        /// </summary>
        public int? VotingId { get; set; }

        /// <summary>
        /// Reference navigation to 被引用的投票
        /// </summary>
        public Voting? Voting { get; set; }

        /// <summary>
        /// FK to 被引用的支線；引用單一投票時為 null
        /// </summary>
        public int? NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 被引用的支線
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// 標記的時間（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; }
    }
}
