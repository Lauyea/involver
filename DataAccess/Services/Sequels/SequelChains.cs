namespace DataAccess.Services.Sequels
{
    /// <summary>
    /// 一部作品與它的前作（Issue #241）
    /// </summary>
    /// <param name="Id">作品或文章 ID</param>
    /// <param name="PrequelId">前作 ID；沒有前作時為 null</param>
    public readonly record struct SequelLink(int Id, int? PrequelId);

    /// <summary>
    /// 續作串的計算（Issue #241）。前作關係是作品上的欄位，續作串由它推算，不另外存。
    /// 資料庫保證一部作品最多一部續作；這裡仍然防禦重複續作與迴圈，壞資料不會造成無窮迴圈。
    /// </summary>
    public static class SequelChains
    {
        /// <summary>
        /// 把作品依前作關係分成續作串，每串由第一部排到最後一部。沒有前作也沒有續作的作品自成一串。
        /// 前作不在 <paramref name="links"/> 裡時（例如別人的作品），當成沒有前作。
        /// </summary>
        /// <param name="links">作品與前作</param>
        /// <returns>續作串；依第一部的 ID 排序</returns>
        public static List<List<int>> Build(IEnumerable<SequelLink> links)
        {
            var prequelOf = new Dictionary<int, int?>();
            foreach (var link in links)
            {
                prequelOf[link.Id] = link.PrequelId;
            }

            // 前作 → 續作；萬一有重複續作，取 ID 最小的，其他的另成一串
            var sequelOf = new Dictionary<int, int>();
            foreach (var (id, prequelId) in prequelOf.OrderBy(p => p.Key))
            {
                if (prequelId is { } p && p != id && prequelOf.ContainsKey(p))
                {
                    sequelOf.TryAdd(p, id);
                }
            }

            var isSequel = sequelOf.Values.ToHashSet();
            var visited = new HashSet<int>();
            var chains = new List<List<int>>();

            // 先從沒有被當成續作的作品往下走；剩下沒走到的只可能是迴圈，從 ID 最小的切開
            var starts = prequelOf.Keys.Where(id => !isSequel.Contains(id)).Order()
                .Concat(prequelOf.Keys.Order());
            foreach (var start in starts)
            {
                if (visited.Contains(start))
                {
                    continue;
                }

                var chain = new List<int>();
                var current = start;
                while (visited.Add(current))
                {
                    chain.Add(current);
                    if (!sequelOf.TryGetValue(current, out current))
                    {
                        break;
                    }
                }

                chains.Add(chain);
            }

            return chains.OrderBy(c => c[0]).ToList();
        }

        /// <summary>
        /// 找出作品所在的續作串，只保留看得到的作品（跳過已刪除或封鎖的作品）
        /// </summary>
        /// <param name="links">作品與前作（要包含看不到的作品，才能跨過它們接起來）</param>
        /// <param name="id">作品 ID</param>
        /// <param name="isVisible">作品是否看得到</param>
        /// <returns>續作串；作品不在 <paramref name="links"/> 裡時為空</returns>
        public static List<int> ChainOf(IEnumerable<SequelLink> links, int id, Func<int, bool> isVisible)
        {
            var chain = Build(links).FirstOrDefault(c => c.Contains(id));
            return chain is null ? [] : chain.Where(isVisible).ToList();
        }

        /// <summary>
        /// 設定 <paramref name="prequelId"/> 為 <paramref name="id"/> 的前作是否會形成迴圈：
        /// 從候選前作一路往前走，走到自己就是迴圈
        /// </summary>
        /// <param name="links">作品與前作</param>
        /// <param name="id">要設定前作的作品；新作品為 null</param>
        /// <param name="prequelId">候選前作</param>
        /// <returns>會形成迴圈時為 true</returns>
        public static bool WouldCreateCycle(IEnumerable<SequelLink> links, int? id, int prequelId)
        {
            if (id is not { } self)
            {
                return false;
            }

            var prequelOf = new Dictionary<int, int?>();
            foreach (var link in links)
            {
                prequelOf[link.Id] = link.PrequelId;
            }

            var visited = new HashSet<int>();
            int? current = prequelId;
            while (current is { } c && visited.Add(c))
            {
                if (c == self)
                {
                    return true;
                }

                current = prequelOf.GetValueOrDefault(c);
            }

            return false;
        }

        /// <summary>
        /// 作品本身與接在它後面的所有作品，也就是設成它的前作會形成迴圈的作品。
        /// 要檢查很多候選前作時用這個，只走訪一次；只檢查一部時用 <see cref="WouldCreateCycle"/>
        /// </summary>
        /// <param name="links">作品與前作</param>
        /// <param name="id">作品 ID</param>
        /// <returns>作品 ID</returns>
        public static HashSet<int> SelfAndSequels(IEnumerable<SequelLink> links, int id)
        {
            var sequels = links
                .Where(l => l.PrequelId != null)
                .ToLookup(l => l.PrequelId!.Value, l => l.Id);
            var result = new HashSet<int> { id };
            var pending = new Queue<int>(result);
            while (pending.TryDequeue(out var current))
            {
                foreach (var sequel in sequels[current].Where(result.Add))
                {
                    pending.Enqueue(sequel);
                }
            }

            return result;
        }

        /// <summary>
        /// 每部作品目前的續作（直接接在它後面的作品，不論是否看得到）；有重複的續作時取 ID 最小的
        /// </summary>
        /// <param name="links">作品與前作</param>
        /// <returns>作品 ID → 續作 ID；沒有續作的作品不列出</returns>
        public static Dictionary<int, int> SequelsByPrequel(IEnumerable<SequelLink> links) =>
            links.Where(l => l.PrequelId != null && l.PrequelId != l.Id)
                .GroupBy(l => l.PrequelId!.Value, l => l.Id)
                .ToDictionary(g => g.Key, g => g.Min());
    }
}
