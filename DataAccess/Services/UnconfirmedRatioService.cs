using DataAccess.Common;
using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 近期新帳號中未驗證 Email 的比例
    /// </summary>
    /// <param name="TotalCount">期間內註冊的帳號數</param>
    /// <param name="UnconfirmedCount">其中還沒有驗證 Email 的帳號數</param>
    /// <param name="IsHigh">帳號數達到最低門檻，而且未驗證比例超過門檻</param>
    public sealed record UnconfirmedRatioResult(int TotalCount, int UnconfirmedCount, bool IsHigh)
    {
        /// <summary>
        /// 未驗證比例（0～1）；沒有新帳號時是 0
        /// </summary>
        public double Ratio => TotalCount == 0 ? 0 : (double)UnconfirmedCount / TotalCount;
    }

    /// <summary>
    /// Issue #259：檢查近期新帳號的未驗證比例。比例偏高通常代表驗證信寄不出去或被擋下
    /// （例如 SendGrid 帳號審查期間，API 回 202 但信件被扣住），由每日排程寫 Warning 觸發警示。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class UnconfirmedRatioService(ApplicationDbContext context)
    {
        /// <summary>
        /// 計算註冊時間在 [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) 的帳號未驗證比例。
        /// 剛註冊的人可能還沒收信，呼叫端應把 <paramref name="toUtc"/> 往前推（例如一小時前）。
        /// </summary>
        /// <param name="fromUtc">開始時間（UTC，含）</param>
        /// <param name="toUtc">結束時間（UTC，不含）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>結果</returns>
        public async Task<UnconfirmedRatioResult> CheckAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
        {
            var users = context.Users
                .Where(u => u.CreatedAt >= fromUtc && u.CreatedAt < toUtc)
                .AsNoTracking();

            var total = await users.CountAsync(cancellationToken);
            var unconfirmed = await users.CountAsync(u => !u.EmailConfirmed, cancellationToken);
            var isHigh = total >= Parameters.UnconfirmedRatioMinUsers
                && unconfirmed > total * Parameters.UnconfirmedRatioThreshold;

            return new UnconfirmedRatioResult(total, unconfirmed, isHigh);
        }
    }
}
