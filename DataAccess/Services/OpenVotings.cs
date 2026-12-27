using DataAccess.Common;
using DataAccess.Models.NovelModel;

namespace DataAccess.Services
{
    /// <summary>
    /// 進行中投票的共用查詢：首頁「投票進行中」與作品頁的投票卡（Issue #296）用同一套條件與排序。
    /// 只看投票與它所在評論的狀態；章節是否已發布、作品是否刪除或封鎖由呼叫端另外篩選。
    /// </summary>
    public static class OpenVotings
    {
        /// <summary>
        /// 只留下還能投票的投票：沒有結束，限時的還沒過期限，限量、限值的還沒達到上限，所在的評論沒有被封鎖
        /// </summary>
        /// <param name="query">投票查詢</param>
        /// <param name="nowLocal">現在時間（伺服器當地時間）。<see cref="Voting.DeadLine"/> 存的是 <see cref="DateTime.Now"/>，要用同一種時間比較</param>
        /// <returns>進行中的投票</returns>
        public static IQueryable<Voting> WhereOpen(this IQueryable<Voting> query, DateTime nowLocal)
            => query.Where(v => !v.End
                && (v.Limit != LimitType.Time || v.DeadLine > nowLocal)
                && (v.Limit != LimitType.Number || v.NumberLimit == null || v.TotalNumber < v.NumberLimit)
                && (v.Limit != LimitType.Value || v.CoinLimit == null || v.TotalCoins < v.CoinLimit))
                .WhereCommentNotBlocked();

        /// <summary>
        /// 排除所在的評論被封鎖的投票（Issue #426）：不列出、也不能再投，已經投的票保留。章節投票不受影響
        /// </summary>
        /// <param name="query">投票查詢</param>
        /// <returns>章節投票，以及所在評論沒有被封鎖的評論投票</returns>
        public static IQueryable<Voting> WhereCommentNotBlocked(this IQueryable<Voting> query)
            => query.Where(v => v.CommentID == null || !v.Comment!.Block);

        /// <summary>
        /// 依「最接近截止」排序：有期限的依期限先後排在前面，沒有期限的（限量、限值）排在後面，再依建立時間由新到舊
        /// </summary>
        /// <param name="query">投票查詢</param>
        /// <returns>排序後的投票</returns>
        public static IOrderedQueryable<Voting> OrderByClosingSoon(this IQueryable<Voting> query)
            => query
                .OrderBy(v => v.DeadLine == null ? 1 : 0)
                .ThenBy(v => v.DeadLine)
                .ThenByDescending(v => v.CreateTime);
    }
}
