using DataAccess.Common;
using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services
{
    /// <summary>
    /// 私人房間的通知可以發給誰（Issue #396）：只有作者與成員。通知會寫出作品標題與內容摘要，
    /// 收件人來自追蹤、投票、留言等紀錄，其中可能有已經離開的成員，或作品改成私人之前的讀者
    /// </summary>
    public sealed class PrivateNovelAudience
    {
        private readonly Dictionary<int, HashSet<string>> _audiences;

        /// <summary>
        /// 建立收件人名單
        /// </summary>
        /// <param name="audiences">私人房間的小說 ID 對應作者與成員</param>
        private PrivateNovelAudience(Dictionary<int, HashSet<string>> audiences)
        {
            _audiences = audiences;
        }

        /// <summary>
        /// 載入這些小說裡私人房間的作者與成員
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="novelIds">小說 ID；公開的小說也可以放進來</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>收件人名單</returns>
        public static async Task<PrivateNovelAudience> LoadAsync(ApplicationDbContext context, IReadOnlyCollection<int> novelIds, CancellationToken cancellationToken = default)
        {
            var novels = await context.Novels
                .Where(n => novelIds.Contains(n.NovelID) && n.Visibility == NovelVisibility.MembersOnly)
                .Select(n => new { n.NovelID, n.ProfileID, MemberIds = n.Members!.Select(m => m.ProfileId).ToList() })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            return new PrivateNovelAudience(novels.ToDictionary(n => n.NovelID, n => n.MemberIds.Append(n.ProfileID).ToHashSet()));
        }

        /// <summary>
        /// 能不能把這部小說的通知發給這位會員
        /// </summary>
        /// <param name="novelId">小說 ID，要在載入時的清單裡</param>
        /// <param name="profileId">收件人</param>
        /// <returns>小說不是私人房間，或收件人是作者、成員時為 true</returns>
        public bool Includes(int novelId, string? profileId)
            => !_audiences.TryGetValue(novelId, out var audience) || (profileId != null && audience.Contains(profileId));
    }
}
