using DataAccess.Common;
using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 清除過期未驗證帳號的結果
    /// </summary>
    /// <param name="CandidateCount">符合刪除條件的帳號數</param>
    /// <param name="DeletedCount">實際刪除的帳號數</param>
    /// <param name="SkippedOverLimit">符合條件的帳號超過單次上限，這次沒有刪除任何帳號</param>
    public sealed record UnconfirmedUserPurgeResult(int CandidateCount, int DeletedCount, bool SkippedOverLimit);

    /// <summary>
    /// Issue #258：刪除註冊後一直沒有完成 Email 驗證的帳號，讓佔用的 Email 與使用者名稱可以重新註冊。
    /// 同時符合下列條件才會刪除：
    /// <list type="bullet">
    /// <item><c>EmailConfirmed</c> 是 false</item>
    /// <item><see cref="InvolverUser.CreatedAt"/> 早於期限</item>
    /// <item>沒有 Profile（Profile 在驗證成功後才建立，作品與 In 幣流水帳都掛在 Profile 底下）</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// 直接用 SQL 刪除 AspNetUsers，Identity 子表（Claims、Logins、Roles、Tokens）由資料庫的 cascade 一起刪除。
    /// Profiles 指向 AspNetUsers 的外鍵是 Restrict，萬一條件有漏洞，有 Profile 的帳號也會刪除失敗。
    /// </remarks>
    /// <param name="context">資料庫內容</param>
    public class UnconfirmedUserPurgeService(ApplicationDbContext context)
    {
        /// <summary>
        /// 每批刪除的帳號數。分批刪除可避免單一 DELETE 鎖太多資料列或超過指令逾時。
        /// </summary>
        public const int BatchSize = 200;

        /// <summary>
        /// 解析設定的保留天數。沒有設定時用 <see cref="Parameters.UnconfirmedUserRetentionDays"/>。
        /// </summary>
        /// <param name="value">設定值</param>
        /// <param name="days">保留天數；設定值無效時是預設值</param>
        /// <returns>設定值有效或沒有設定時為 true；有設定但不是正整數時為 false</returns>
        public static bool TryParseRetentionDays(string? value, out int days)
        {
            days = Parameters.UnconfirmedUserRetentionDays;
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            if (int.TryParse(value, out var parsed) && parsed > 0)
            {
                days = parsed;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 刪除註冊時間早於 <paramref name="cutoffUtc"/> 的未驗證帳號。
        /// 符合條件的帳號超過 <paramref name="maxDeletions"/> 時不刪除任何帳號，由呼叫端寫 Warning，
        /// 避免條件出錯（例如註冊時間沒有寫入）時一次刪掉大量帳號。
        /// </summary>
        /// <param name="cutoffUtc">刪除註冊時間早於此時間（UTC）的帳號</param>
        /// <param name="maxDeletions">單次最多刪除的帳號數</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>清除結果</returns>
        public async Task<UnconfirmedUserPurgeResult> PurgeAsync(DateTime cutoffUtc, int maxDeletions, CancellationToken cancellationToken = default)
        {
            var candidateCount = await Candidates(cutoffUtc).CountAsync(cancellationToken);
            if (candidateCount > maxDeletions)
            {
                return new UnconfirmedUserPurgeResult(candidateCount, 0, SkippedOverLimit: true);
            }

            int totalDeleted = 0;
            while (totalDeleted < maxDeletions)
            {
                var ids = await Candidates(cutoffUtc)
                    .OrderBy(u => u.Id)
                    .Select(u => u.Id)
                    .Take(Math.Min(BatchSize, maxDeletions - totalDeleted))
                    .ToListAsync(cancellationToken);
                if (ids.Count == 0)
                {
                    break;
                }

                // 刪除時再套一次條件：查詢之後才完成驗證或建立 Profile 的帳號不會被刪掉
                totalDeleted += await Candidates(cutoffUtc)
                    .Where(u => ids.Contains(u.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            return new UnconfirmedUserPurgeResult(candidateCount, totalDeleted, SkippedOverLimit: false);
        }

        /// <summary>
        /// 符合刪除條件的帳號
        /// </summary>
        /// <param name="cutoffUtc">註冊時間早於此時間（UTC）</param>
        /// <returns>查詢</returns>
        private IQueryable<InvolverUser> Candidates(DateTime cutoffUtc) =>
            context.Users
                .Where(u => !u.EmailConfirmed
                    && u.CreatedAt < cutoffUtc
                    && !context.Profiles.Any(p => p.ProfileID == u.Id));
    }
}
