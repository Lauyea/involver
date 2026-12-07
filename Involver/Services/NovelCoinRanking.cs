using System.Linq.Expressions;

using DataAccess.Data;
using DataAccess.Models.NovelModel;
using DataAccess.Services.Abuse;

namespace Involver.Services;

/// <summary>
/// 作品列表「依 In 幣排序」的排序值（Issue #327）：月累積與總累積 In 幣，扣掉目前不可信帳號（被封鎖、註冊未滿天數）用虛擬 In 幣投的票。
/// 卡片上照樣顯示原始的 In 幣；新帳號滿天數後，它的票就會自動計入排序
/// </summary>
public static class NovelCoinRanking
{
    /// <summary>
    /// 依可信的 In 幣排序：先比本月，同分再比總累積
    /// </summary>
    /// <param name="novels">作品查詢</param>
    /// <param name="context">資料庫</param>
    /// <param name="minAccountAgeDays">新帳號天數（推薦設定的 <c>TrustMinAccountAgeDays</c>）</param>
    /// <param name="utcNow">目前的 UTC 時間</param>
    /// <param name="localNow">伺服器本地的現在時間</param>
    /// <param name="descending">由多到少</param>
    /// <returns>排序後的查詢</returns>
    public static IOrderedQueryable<Novel> OrderByTrustedCoins(
        this IQueryable<Novel> novels,
        ApplicationDbContext context,
        int minAccountAgeDays,
        DateTime utcNow,
        DateTime localNow,
        bool descending)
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
        return descending
            ? novels.OrderByDescending(monthly).ThenByDescending(total).ThenByDescending(n => n.NovelID)
            : novels.OrderBy(monthly).ThenBy(total).ThenBy(n => n.NovelID);
    }
}
