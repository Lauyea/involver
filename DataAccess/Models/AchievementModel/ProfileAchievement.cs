using System.ComponentModel.DataAnnotations.Schema;

namespace DataAccess.Models.AchievementModel
{
    /// <summary>
    /// Many-to-many join table for Profile and Achievement
    /// </summary>
    /// <remarks>
    /// 管理者撤回時不刪除紀錄，只填 <see cref="RevokedAt"/>。查詢預設用 <see cref="NotRevokedFilter"/> 排除撤回的紀錄；
    /// 判斷「能不能解鎖」的地方要用 <c>IgnoreQueryFilters</c> 把撤回的也算進來，否則會再解鎖一次
    /// </remarks>
    public class ProfileAchievement
    {
        /// <summary>
        /// 排除已撤回紀錄的全域查詢篩選名稱
        /// </summary>
        public const string NotRevokedFilter = "NotRevoked";

        /// <summary>
        /// Sequence number
        /// </summary>
        [DatabaseGenerated(DatabaseGeneratedOption.Computed)]
        public int SeqNo { get; set; }

        /// <summary>
        /// 成就日期
        /// </summary>
        public DateTime AchieveDate { get; set; }

        /// <summary>
        /// 解鎖時實際發放的虛擬 In 幣；補發但不發幣時為 0
        /// </summary>
        [Column(TypeName = "money")]
        public decimal RewardedCoins { get; set; }

        /// <summary>
        /// 管理者撤回的時間（UTC）；沒有撤回時為 null。撤回後不會再自動解鎖，管理者重新頒發時清掉
        /// </summary>
        public DateTime? RevokedAt { get; set; }

        /// <summary>
        /// FK to Profile
        /// </summary>
        public string? ProfileID { get; set; }
        /// <summary>
        /// Navigation to Profile
        /// </summary>
        public Profile? Profile { get; set; }

        /// <summary>
        /// FK to Achievement
        /// </summary>
        public int AchievementID { get; set; }
        /// <summary>
        /// Navigation to Achievement
        /// </summary>
        public Achievement? Achievement { get; set; }
    }
}