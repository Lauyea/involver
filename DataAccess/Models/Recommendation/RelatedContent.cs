using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.Recommendation
{
    /// <summary>
    /// 預先算好的相似作品：作品詳細頁的「推薦創作」只讀這張表，不在請求時即時計算。
    /// 由推薦排程和 <see cref="UserRecommendation"/> 一起整批取代。
    /// 來源與相似作品是同一種內容（小說對小說、文章對文章），不設 FK。
    /// </summary>
    public class RelatedContent
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public long Id { get; set; }

        /// <summary>
        /// 內容類型（來源與相似作品相同）
        /// </summary>
        public RecommendationContentType ContentType { get; set; }

        /// <summary>
        /// 來源作品或文章 ID
        /// </summary>
        public int ContentId { get; set; }

        /// <summary>
        /// 相似的作品或文章 ID
        /// </summary>
        public int RelatedContentId { get; set; }

        /// <summary>
        /// 排名（從 0 開始）
        /// </summary>
        public int Rank { get; set; }

        /// <summary>
        /// 分數
        /// </summary>
        public double Score { get; set; }

        /// <summary>
        /// 推薦理由，例如「讀過這部的人也在看」、「同樣有 #奇幻」
        /// </summary>
        [Required]
        [StringLength(100)]
        public required string Reason { get; set; }

        /// <summary>
        /// 計算時使用的設定版本；使用程式預設值時為 null
        /// </summary>
        public int? SettingVersion { get; set; }

        /// <summary>
        /// 計算時間（UTC）
        /// </summary>
        public DateTime ComputedAt { get; set; }
    }
}
