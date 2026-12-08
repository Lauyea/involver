using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 飛輪分享圈的數字（Issue #298）
    /// </summary>
    /// <param name="Shares">按下分享的次數</param>
    /// <param name="Visitors">從分享連結進來的不重複訪客</param>
    /// <param name="AnonymousVisitors"><paramref name="Visitors"/> 之中，進來時沒有登入的訪客</param>
    public readonly record struct ShareCounts(int Shares, int Visitors, int AnonymousVisitors)
    {
        /// <summary>
        /// 每次分享帶進的讀者數（四捨五入到小數兩位）；沒有分享時無法計算，回傳 null
        /// </summary>
        public decimal? VisitorsPerShare => Shares == 0 ? null : Math.Round((decimal)Visitors / Shares, 2);
    }

    /// <summary>
    /// 後台指標的計算：分享圈（Issue #298）
    /// </summary>
    public static partial class DashboardMetrics
    {
        /// <summary>
        /// 分享圈：期間內按下分享的次數，以及從分享連結進來的不重複訪客。
        /// 同一個訪客在期間內看了多份內容只算一位；同一位訪客進來時有時登入、有時沒登入，雜湊不同，會各算一位
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="utcStart">起始時間（含，UTC）</param>
        /// <param name="utcEnd">結束時間（不含，UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>分享次數與分享帶進的訪客</returns>
        public static async Task<ShareCounts> CountSharesAsync(
            ApplicationDbContext context,
            DateTime utcStart,
            DateTime utcEnd,
            CancellationToken cancellationToken = default)
        {
            var shares = await context.ShareEvents
                .CountAsync(s => s.SharedAt >= utcStart && s.SharedAt < utcEnd, cancellationToken);

            var visitors = await context.ShareVisits
                .Where(v => v.VisitedAt >= utcStart && v.VisitedAt < utcEnd)
                .Select(v => new { v.VisitorHash, v.IsMember })
                .Distinct()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var distinctVisitors = visitors.Select(v => v.VisitorHash).Distinct().Count();
            var anonymousVisitors = visitors.Where(v => !v.IsMember).Select(v => v.VisitorHash).Distinct().Count();
            return new ShareCounts(shares, distinctVisitors, anonymousVisitors);
        }
    }
}
