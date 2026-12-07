using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;

namespace DataAccess.Services.Abuse
{
    /// <summary>
    /// 投票的帳號可信度（Issue #327）。
    /// 新帳號的票照常計入投票結果，只在全站排行、給作者看的來源與異常偵測裡區分；
    /// 天數沿用推薦設定的 <c>TrustMinAccountAgeDays</c>，帳號滿天數後票就自動計入排行。
    /// </summary>
    /// <remarks>
    /// <c>Profile.EnrollmentDate</c> 是伺服器本地時間，<see cref="Vote.CreatedAt"/> 是 UTC，比較時要換算。
    /// </remarks>
    public static class VoteTrust
    {
        /// <summary>
        /// 台灣時間與 UTC 的時差。台灣沒有日光節約時間，固定 +8 小時
        /// </summary>
        private const int TaiwanUtcOffsetHours = 8;

        /// <summary>
        /// 台灣時間本月 1 日 00:00 的 UTC 時間。每月排程在月初把作品的月累積 In 幣歸零，
        /// 這之後的票才算進 <c>MonthlyCoins</c>
        /// </summary>
        /// <param name="utcNow">目前的 UTC 時間</param>
        /// <returns>本月開始的 UTC 時間</returns>
        public static DateTime MonthStartUtc(DateTime utcNow)
        {
            var taiwanNow = utcNow.AddHours(TaiwanUtcOffsetHours);
            return new DateTime(taiwanNow.Year, taiwanNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-TaiwanUtcOffsetHours);
        }

        /// <summary>
        /// 目前不可信的帳號：被封鎖，或註冊未滿指定天數
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="minAccountAgeDays">新帳號天數；0 表示只排除被封鎖的帳號</param>
        /// <param name="localNow">伺服器本地的現在時間（和 <c>EnrollmentDate</c> 同一時區）</param>
        /// <returns>Profile ID 的查詢</returns>
        public static IQueryable<string> UntrustedProfileIds(ApplicationDbContext context, int minAccountAgeDays, DateTime localNow)
        {
            var enrolledAfter = localNow.AddDays(-minAccountAgeDays);
            return context.Profiles
                .Where(p => p.Banned || (minAccountAgeDays > 0 && p.EnrollmentDate > enrolledAfter))
                .Select(p => p.ProfileID);
        }

        /// <summary>
        /// 不計入全站排行的票：目前不可信的帳號用虛擬 In 幣投的有效票。
        /// 實體 In 幣是付費取得，造假成本高，照常計入；對不回流水帳的舊票（幣別為 null）當成虛擬 In 幣
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="minAccountAgeDays">新帳號天數</param>
        /// <param name="localNow">伺服器本地的現在時間</param>
        /// <returns>票的查詢</returns>
        public static IQueryable<Vote> UntrustedVirtualVotes(ApplicationDbContext context, int minAccountAgeDays, DateTime localNow)
        {
            var untrusted = UntrustedProfileIds(context, minAccountAgeDays, localNow);
            return context.Votes
                .Where(v => v.RevokedAt == null && v.Value > 0 && v.CoinType != CoinType.Real)
                .Where(v => v.OwnerID != null && untrusted.Contains(v.OwnerID));
        }

        /// <summary>
        /// 投票時帳號是否註冊未滿指定天數
        /// </summary>
        /// <param name="voteCreatedAtUtc">投票時間（UTC）；null（舊票）時無法判斷，回傳 false</param>
        /// <param name="enrolledAtLocal">註冊時間（伺服器本地時間）</param>
        /// <param name="minAccountAgeDays">新帳號天數；0 時一律回傳 false</param>
        /// <param name="localUtcOffset">伺服器本地時間與 UTC 的時差</param>
        /// <returns>是新帳號</returns>
        public static bool WasNewAccountWhenVoting(DateTime? voteCreatedAtUtc, DateTime enrolledAtLocal, int minAccountAgeDays, TimeSpan localUtcOffset)
        {
            if (voteCreatedAtUtc is not { } votedAt || minAccountAgeDays <= 0)
            {
                return false;
            }

            var enrolledAtUtc = enrolledAtLocal - localUtcOffset;
            return votedAt - enrolledAtUtc < TimeSpan.FromDays(minAccountAgeDays);
        }
    }
}
