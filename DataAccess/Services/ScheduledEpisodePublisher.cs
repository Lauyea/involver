using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// Issue #270：處理「排定的章節發布時要做的事」。章節本身到了時間就會出現（見 <see cref="EpisodePublishing"/>），
    /// 這裡只把小說的更新時間推進到章節的發布時間，讓「最近更新」排序正確。由排程定期執行，可以重複執行。
    /// Issue #294 起立即發布的章節也有發布時間，會一起被掃到；它們的小說在發布當下已經更新，小說的更新時間只會往後推，不受影響。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    public class ScheduledEpisodePublisher(ApplicationDbContext context)
    {
        /// <summary>
        /// 往回看多久內發布的章節。排程每 10 分鐘執行一次，留兩天讓排程停擺一陣子也能補上
        /// </summary>
        public static readonly TimeSpan LookBack = TimeSpan.FromDays(2);

        /// <summary>
        /// 把最近發布的排定章節所屬小說的更新時間，推進到章節的發布時間。小說的更新時間只會往後推，不會倒退
        /// </summary>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>更新了幾部小說</returns>
        public async Task<int> UpdateNovelTimesAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var since = nowUtc - LookBack;

            // 章節的 UpdateTime 在排定時已設為發布時間（網站的當地時間），直接沿用，不在排程端換算時區
            var due = await context.Episodes
                .Where(e => !e.IsDeleted && e.PublishAt != null && e.PublishAt > since && e.PublishAt <= nowUtc)
                .GroupBy(e => e.NovelID)
                .Select(g => new { NovelId = g.Key, PublishedAt = g.Max(e => e.UpdateTime) })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var updated = 0;
            foreach (var item in due)
            {
                updated += await context.Novels
                    .Where(n => n.NovelID == item.NovelId && n.UpdateTime < item.PublishedAt)
                    .ExecuteUpdateAsync(s => s.SetProperty(n => n.UpdateTime, item.PublishedAt), cancellationToken);
            }

            return updated;
        }
    }
}
