using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Involver.Common;

/// <summary>
/// 列表的總筆數（「共 N 篇」與總頁數）短暫快取：總數很少變動，不必每次請求都重算（Issue #357）。
/// 只快取沒有搜尋文字、看到的範圍與身分無關的情況（未登入或管理者）；其他情況每次都重算。
/// </summary>
public static class ListCountCache
{
    /// <summary>
    /// 快取多久：新發表的作品最晚這麼久之後才算進總數
    /// </summary>
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 建立快取的 key；不能快取時回傳 null
    /// </summary>
    /// <param name="list">列表名稱，例如 <c>articles</c>、<c>novels</c></param>
    /// <param name="searchString">搜尋文字；有搜尋時不快取（組合太多，命中率低）</param>
    /// <param name="categoryId">分類篩選的標籤 ID；沒有篩選時為 null</param>
    /// <param name="canSeeBlocked">是否能看到所有被封鎖的作品（管理者）</param>
    /// <param name="currentUserId">目前使用者 ID；一般會員看得到自己被封鎖的作品，總數因人而異，不快取</param>
    /// <returns>快取的 key，或 null</returns>
    public static string BuildKey(string list, string searchString, int? categoryId, bool canSeeBlocked, string currentUserId)
    {
        if (!string.IsNullOrEmpty(searchString))
        {
            return null;
        }

        string viewer;
        if (canSeeBlocked)
        {
            viewer = "managers";
        }
        else if (currentUserId == null)
        {
            viewer = "anonymous";
        }
        else
        {
            return null;
        }

        return $"ListCount:{list}:{viewer}:{categoryId?.ToString() ?? "all"}";
    }

    /// <summary>
    /// 取得總筆數：key 為 null 時直接計算；否則先找快取，沒有才計算並存入
    /// </summary>
    /// <typeparam name="T">查詢的資料型別</typeparam>
    /// <param name="cache">記憶體快取</param>
    /// <param name="key"><see cref="BuildKey"/> 建立的 key</param>
    /// <param name="source">已套用所有篩選條件的查詢</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>總筆數</returns>
    public static async Task<int> GetOrCountAsync<T>(IMemoryCache cache, string key, IQueryable<T> source, CancellationToken cancellationToken)
    {
        if (key == null)
        {
            return await source.CountAsync(cancellationToken);
        }

        if (cache.TryGetValue(key, out int cached))
        {
            return cached;
        }

        var count = await source.CountAsync(cancellationToken);
        cache.Set(key, count, Duration);
        return count;
    }
}
