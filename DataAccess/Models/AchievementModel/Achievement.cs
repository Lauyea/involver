using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using DataAccess.Common;

namespace DataAccess.Models.AchievementModel
{
    /// <summary>
    /// 成就表。成就的內容（名稱、條件、門檻）只存在資料庫，由管理員在後台建立或匯入，不寫在程式碼裡
    /// </summary>
    public class Achievement
    {
        /// <summary>
        /// PK
        /// </summary>
        public int AchievementID { get; set; }

        /// <summary>
        /// 代碼（英數字，唯一）。建立後不能修改，匯入時用來比對同一個成就
        /// </summary>
        [Required]
        [StringLength(Parameters.AchievementCodeLength)]
        public required string Code { get; set; }

        /// <summary>
        /// 名稱
        /// </summary>
        [Required]
        [StringLength(Parameters.AchievementCodeLength)]
        public required string Title { get; set; }

        /// <summary>
        /// 說明
        /// </summary>
        [StringLength(Parameters.AchievementContentLength)]
        public string? Content { get; set; }

        /// <summary>
        /// 分類
        /// </summary>
        public AchievementCategory Category { get; set; } = AchievementCategory.Special;

        /// <summary>
        /// 等級，決定預設獎勵與顯示顏色
        /// </summary>
        public AchievementTier Tier { get; set; } = AchievementTier.Bronze;

        /// <summary>
        /// 解鎖時發放的虛擬 In 幣；null 時依等級發放（見 <see cref="Parameters.GetAchievementAward"/>）
        /// </summary>
        [Column(TypeName = "money")]
        public decimal? Reward { get; set; }

        /// <summary>
        /// Font Awesome 圖示名稱，例如 <c>fa-feather</c>（顯示時加上 <c>fa-solid</c>）
        /// </summary>
        [StringLength(Parameters.AchievementIconLength)]
        public string? Icon { get; set; }

        /// <summary>
        /// 解鎖條件的種類
        /// </summary>
        public AchievementMetric Metric { get; set; } = AchievementMetric.Manual;

        /// <summary>
        /// 門檻：指標的數值 ≥ 門檻時解鎖。<see cref="AchievementMetric.Manual"/> 不使用
        /// </summary>
        public int Threshold { get; set; }

        /// <summary>
        /// 隱藏成就：解鎖前不會出現在任何地方
        /// </summary>
        public bool IsHidden { get; set; }

        /// <summary>
        /// 是否發放。停發後不再解鎖，已取得的保留
        /// </summary>
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// 同分類內的顯示順序（小的在前）
        /// </summary>
        public int SortOrder { get; set; }

        /// <summary>
        /// 建立時間（伺服器本地時間）
        /// </summary>
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// 最後修改時間（伺服器本地時間）
        /// </summary>
        public DateTime UpdatedAt { get; set; }

        /// <summary>
        /// Collection navigation to Profiles
        /// </summary>
        public ICollection<Profile>? Profiles { get; set; }

        /// <summary>
        /// Many-to-many join table for Profiles
        /// </summary>
        public List<ProfileAchievement>? ProfileAchievements { get; set; }
    }
}
