using DataAccess.Models.NovelModel;

namespace DataAccess.Services
{
    /// <summary>
    /// Issue #270：章節的定時發布。
    /// <see cref="Episode.PublishAt"/> 是發布時間（排定的，或立即發布當下的，Issue #294）。
    /// 是否已發布在查詢時判斷（<c>PublishAt</c> 已經到了；#294 之前的舊資料是 null，也視為已發布），
    /// 不需要排程改狀態，時間也精準。發布後要做的事（更新小說的更新時間）由 <see cref="ScheduledEpisodePublisher"/> 處理。
    /// </summary>
    public static class EpisodePublishing
    {
        /// <summary>
        /// 台灣時間與 UTC 的時差。台灣沒有日光節約時間，固定 +8 小時，不依賴伺服器的時區設定
        /// </summary>
        public static readonly TimeSpan TaiwanOffset = TimeSpan.FromHours(8);

        /// <summary>
        /// 只留下已發布的章節
        /// </summary>
        /// <param name="query">章節查詢</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>已發布的章節</returns>
        public static IQueryable<Episode> WherePublished(this IQueryable<Episode> query, DateTime nowUtc)
            => query.Where(e => e.PublishAt == null || e.PublishAt <= nowUtc);

        /// <summary>
        /// 依觀看者決定是否包含尚未發布的章節：作者本人看得到全部，其他人只看得到已發布的
        /// </summary>
        /// <param name="query">章節查詢</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <param name="includeScheduled">是否包含排定中、尚未發布的章節</param>
        /// <returns>觀看者看得到的章節</returns>
        public static IQueryable<Episode> WhereVisible(this IQueryable<Episode> query, DateTime nowUtc, bool includeScheduled)
            => includeScheduled ? query : query.WherePublished(nowUtc);

        /// <summary>
        /// 章節是否已發布
        /// </summary>
        /// <param name="episode">章節</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>沒有排定時間，或排定的時間已經到了</returns>
        public static bool IsPublished(this Episode episode, DateTime nowUtc)
            => episode.PublishAt == null || episode.PublishAt <= nowUtc;

        /// <summary>
        /// 把作者輸入的台灣時間轉成 UTC
        /// </summary>
        /// <param name="taiwanTime">台灣時間（Kind 不論，一律當成台灣時間）</param>
        /// <returns>UTC 時間</returns>
        public static DateTime TaiwanToUtc(DateTime taiwanTime)
            => DateTime.SpecifyKind(DateTime.SpecifyKind(taiwanTime, DateTimeKind.Unspecified) - TaiwanOffset, DateTimeKind.Utc);

        /// <summary>
        /// 把 UTC 時間轉成台灣時間，供畫面顯示
        /// </summary>
        /// <param name="utcTime">UTC 時間（從資料庫讀出時 Kind 是 Unspecified，一律當成 UTC）</param>
        /// <returns>台灣時間</returns>
        public static DateTime UtcToTaiwan(DateTime utcTime)
            => DateTime.SpecifyKind(DateTime.SpecifyKind(utcTime, DateTimeKind.Unspecified) + TaiwanOffset, DateTimeKind.Unspecified);

        /// <summary>
        /// 把 UTC 時間轉成伺服器的當地時間。章節與小說的 <c>UpdateTime</c> 沿用 <see cref="DateTime.Now"/>，排定發布的章節要存成同一種時間
        /// </summary>
        /// <param name="utcTime">UTC 時間</param>
        /// <returns>伺服器當地時間</returns>
        public static DateTime UtcToServerLocal(DateTime utcTime)
            => DateTime.SpecifyKind(utcTime, DateTimeKind.Utc).ToLocalTime();

        /// <summary>
        /// 把伺服器的當地時間轉成 UTC。投票期限（<c>DeadLine</c>）沿用 <see cref="DateTime.Now"/>，寫入 UTC 欄位前要換算
        /// </summary>
        /// <param name="serverLocalTime">伺服器當地時間（從資料庫讀出時 Kind 是 Unspecified，一律當成當地時間）</param>
        /// <returns>UTC 時間</returns>
        public static DateTime ServerLocalToUtc(DateTime serverLocalTime)
            => DateTime.SpecifyKind(serverLocalTime, DateTimeKind.Local).ToUniversalTime();
    }
}
