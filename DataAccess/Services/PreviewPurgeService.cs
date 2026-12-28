using DataAccess.Common;
using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 刪除過期或已撤銷的小說試閱。失效的試閱任何人都讀不到內容，每筆最多約 128 KB，不刪會一直佔用資料庫。
    /// 失效後保留 <see cref="Parameters.PreviewRetentionDays"/> 天，這段期間打開連結仍會說明是過期還是撤銷，刪除後則是找不到頁面。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class PreviewPurgeService(ApplicationDbContext context)
    {
        /// <summary>
        /// 每批刪除的筆數。內容很大，一次刪太多會讓交易記錄變大，也可能超過指令逾時
        /// </summary>
        public const int BatchSize = 100;

        /// <summary>
        /// 分批刪除在 <paramref name="cutoffUtc"/> 之前就過期或撤銷的試閱，直到沒有可刪的為止
        /// </summary>
        /// <param name="cutoffUtc">刪除失效時間早於此時間（UTC）的試閱</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>刪除的筆數</returns>
        public async Task<int> PurgeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            var totalDeleted = 0;
            int deleted;

            do
            {
                deleted = await context.Previews
                    .Where(p => p.ExpiresAt < cutoffUtc || p.RevokedAt < cutoffUtc)
                    .OrderBy(p => p.Id)
                    .Take(BatchSize)
                    .ExecuteDeleteAsync(cancellationToken);
                totalDeleted += deleted;
            }
            while (deleted == BatchSize);

            return totalDeleted;
        }
    }
}
