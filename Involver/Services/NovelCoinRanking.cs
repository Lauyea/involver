using System.Linq.Expressions;

using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services.Abuse;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Services;

/// <summary>
/// 作品列表「依 In 幣排序」的排序值（Issue #327）：月累積與總累積 In 幣，扣掉目前不可信帳號（被封鎖、註冊未滿天數）用虛擬 In 幣投的票。
/// 卡片上照樣顯示原始的 In 幣；新帳號滿天數後，它的票就會自動計入排序
/// </summary>
public static class NovelCoinRanking
{
    /// <summary>
    /// 名次快取多久：新的票最晚這麼久之後才影響排序
    /// </summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 最多快取前幾名，避免作品一直增加時快取跟著無限變大。每一名約 30 個位元組，全滿約 0.6 MB
    /// </summary>
    public const int MaxRankedNovels = 20_000;

    /// <summary>
    /// 取得所有作品的名次，短暫快取：排序值要加總每部作品的票，而列表任何人都能打開。
    /// 名次包含不公開的作品，只能用來排序（<see cref="SortByRank"/>）；誰看得到由呼叫端每次重新查詢
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="cache">快取</param>
    /// <param name="minAccountAgeDays">新帳號天數（推薦設定的 <c>TrustMinAccountAgeDays</c>）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>作品 ID → 名次（0 是 In 幣最多的）；<see cref="MaxRankedNovels"/> 名以後的沒有值</returns>
    public static async Task<IReadOnlyDictionary<int, int>> GetRanksAsync(
        ApplicationDbContext context,
        IMemoryCache cache,
        int minAccountAgeDays,
        CancellationToken cancellationToken)
    {
        var key = $"NovelCoinRanking:{minAccountAgeDays}";
        if (cache.TryGetValue(key, out IReadOnlyDictionary<int, int> cached))
        {
            return cached;
        }

        var ids = await context.Novels
            .OrderByTrustedCoins(context, minAccountAgeDays, DateTime.UtcNow, DateTime.Now)
            .Select(n => n.NovelID)
            .Take(MaxRankedNovels)
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<int, int> ranks = ids.Index().ToDictionary(x => x.Item, x => x.Index);
        cache.Set(key, ranks, CacheDuration);
        return ranks;
    }

    /// <summary>
    /// 依名次排序作品
    /// </summary>
    /// <param name="novelIds">要排序的作品 ID，由呼叫端篩選成觀看者看得到的</param>
    /// <param name="ranks"><see cref="GetRanksAsync"/> 的名次；沒有名次的（剛發表、名次太後面）當成 In 幣最少</param>
    /// <param name="descending">由多到少</param>
    /// <returns>排序後的作品 ID</returns>
    public static List<int> SortByRank(IEnumerable<int> novelIds, IReadOnlyDictionary<int, int> ranks, bool descending)
    {
        // 同分時依 ID 決定順序，和 OrderByTrustedCoins 一致，分頁才不會重複或漏掉
        var sorted = novelIds
            .OrderBy(id => ranks.TryGetValue(id, out var rank) ? rank : int.MaxValue)
            .ThenByDescending(id => id)
            .ToList();
        if (!descending)
        {
            sorted.Reverse();
        }

        return sorted;
    }

    /// <summary>
    /// 依可信的 In 幣由多到少排序：先比本月，同分再比總累積
    /// </summary>
    /// <param name="novels">作品查詢</param>
    /// <param name="context">資料庫</param>
    /// <param name="minAccountAgeDays">新帳號天數（推薦設定的 <c>TrustMinAccountAgeDays</c>）</param>
    /// <param name="utcNow">目前的 UTC 時間</param>
    /// <param name="localNow">伺服器本地的現在時間</param>
    /// <returns>排序後的查詢</returns>
    public static IOrderedQueryable<Novel> OrderByTrustedCoins(
        this IQueryable<Novel> novels,
        ApplicationDbContext context,
        int minAccountAgeDays,
        DateTime utcNow,
        DateTime localNow)
    {
        var untrusted = VoteTrust.UntrustedVirtualVotes(context, minAccountAgeDays, localNow);
        var monthStart = VoteTrust.MonthStartUtc(utcNow);

        // 直接在 OrderBy 裡算排序值，不投影成匿名型別，作品的 Include 才不會被忽略
        Expression<Func<Novel, decimal>> monthly = n => n.MonthlyCoins - (untrusted
            .Where(v => v.CreatedAt >= monthStart && v.NormalOption!.Voting!.Episode!.NovelID == n.NovelID)
            .Sum(v => (decimal?)v.Value) ?? 0);
        Expression<Func<Novel, decimal>> total = n => n.TotalCoins - (untrusted
            .Where(v => v.NormalOption!.Voting!.Episode!.NovelID == n.NovelID)
            .Sum(v => (decimal?)v.Value) ?? 0);

        // 同分時依 ID 決定順序，分頁才不會重複或漏掉
        return novels.OrderByDescending(monthly).ThenByDescending(total).ThenByDescending(n => n.NovelID);
    }
}
