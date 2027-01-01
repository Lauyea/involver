using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services.RoutineWork
{
    /// <summary>
    /// 重置每日、每週任務。任務旗標從 false 變成 true 時發獎勵，並在同一個交易寫入流水帳，
    /// 所以「這個週期領過沒有」以流水帳為準：這個週期已經領過獎勵的旗標不重置，其他的才歸零。
    /// 重跑、晚跑或同時執行都不會讓會員在同一個週期領兩次。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class MissionResetService(ApplicationDbContext context)
    {
        /// <summary>
        /// 每次更新的任務筆數，避免一個 UPDATE 帶太多參數
        /// </summary>
        private const int UpdateBatchSize = 500;

        /// <summary>
        /// 每週任務的旗標，以及完成時寫入流水帳的備註。備註由網站的 <c>MissionService</c> 寫入，
        /// 兩邊必須一致，由 <c>MissionResetServiceTests</c> 實際完成任務來檢查
        /// </summary>
        private static readonly (string Flag, string Note)[] WeeklyMissions =
        [
            (nameof(Missions.WatchArticle), $"每週任務：{nameof(Missions.WatchArticle)}"),
            (nameof(Missions.Vote), $"每週任務：{nameof(Missions.Vote)}"),
            (nameof(Missions.LeaveComment), $"每週任務：{nameof(Missions.LeaveComment)}"),
            (nameof(Missions.ViewAnnouncement), $"每週任務：{nameof(Missions.ViewAnnouncement)}"),
            (nameof(Missions.ShareCreation), $"每週任務：{nameof(Missions.ShareCreation)}"),
            (nameof(Missions.BeAgreed), $"每週任務：{nameof(Missions.BeAgreed)}"),
            (nameof(Missions.CompleteOtherMissions), "每週任務：完成其他所有每週任務"),
        ];

        /// <summary>
        /// 重置每日登入任務
        /// </summary>
        /// <param name="dayStartUtc">今天 00:00 的 UTC 時間</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>重置的旗標數</returns>
        public Task<int> ResetDailyAsync(DateTime dayStartUtc, CancellationToken cancellationToken = default) =>
            RoutineTransaction.ExecuteAsync(
                context,
                "Missions",
                token => ResetAsync(
                    nameof(Missions.DailyLogin),
                    context.CoinTransactions.Where(t => t.TransactionType == CoinTransactionType.LoginReward && t.CreatedAt >= dayStartUtc),
                    token),
                cancellationToken);

        /// <summary>
        /// 重置所有每週任務
        /// </summary>
        /// <param name="weekStartUtc">這一週星期一 00:00 的 UTC 時間</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>重置的旗標數（一位會員最多 7 個）</returns>
        public Task<int> ResetWeeklyAsync(DateTime weekStartUtc, CancellationToken cancellationToken = default) =>
            RoutineTransaction.ExecuteAsync(
                context,
                "Missions",
                async token =>
                {
                    var total = 0;
                    foreach (var (flag, note) in WeeklyMissions)
                    {
                        total += await ResetAsync(
                            flag,
                            context.CoinTransactions.Where(t => t.TransactionType == CoinTransactionType.MissionReward && t.Note == note && t.CreatedAt >= weekStartUtc),
                            token);
                    }

                    return total;
                },
                cancellationToken);

        /// <summary>
        /// 重置一個旗標。先查出要重置的會員再更新：旗標還是 true 的會員在重置之前不可能再領，
        /// 而查詢之後才領獎的會員不在名單裡。合成一個 UPDATE 時，兩張表可能讀到不同時間的資料，把剛領完的旗標也歸零
        /// </summary>
        /// <param name="flag">旗標的屬性名稱</param>
        /// <param name="rewards">這個週期發出的獎勵</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>重置的筆數</returns>
        private async Task<int> ResetAsync(string flag, IQueryable<CoinTransaction> rewards, CancellationToken cancellationToken)
        {
            var ids = await context.Missions
                .Where(m => EF.Property<bool>(m, flag) && !rewards.Any(t => t.ProfileId == m.ProfileID))
                .Select(m => m.MissionsID)
                .ToListAsync(cancellationToken);

            var updated = 0;
            foreach (var batch in ids.Chunk(UpdateBatchSize))
            {
                updated += await context.Missions
                    .Where(m => batch.Contains(m.MissionsID))
                    .ExecuteUpdateAsync(s => s.SetProperty(m => EF.Property<bool>(m, flag), false), cancellationToken);
            }

            return updated;
        }
    }
}
