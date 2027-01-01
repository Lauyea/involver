using DataAccess.Services.Abuse;

namespace DataAccess.Services.RoutineWork
{
    /// <summary>
    /// 排程這次執行屬於哪一天、哪一週、哪一月。所有步驟用同一份，重跑同一個週期時得到相同的週期。
    /// </summary>
    public sealed record RoutineClock
    {
        /// <summary>
        /// 計時器可能提早一點點觸發。午夜前幾秒開始的執行算成下一天，否則會去處理前一個週期，
        /// 而那個週期已經處理過，剛結束的這一天反而漏掉。不能設太長：這幾秒內手動重跑也會算成下一天，提早重置任務
        /// </summary>
        public static readonly TimeSpan EarlyTriggerTolerance = TimeSpan.FromSeconds(5);

        private readonly TimeZoneInfo _timeZone;

        /// <summary>
        /// 建立這次執行的時間
        /// </summary>
        /// <param name="utcNow">目前的 UTC 時間</param>
        /// <param name="timeZone">伺服器時區（正式環境是台灣時間）</param>
        public RoutineClock(DateTime utcNow, TimeZoneInfo timeZone)
        {
            _timeZone = timeZone;
            var adjustedUtc = DateTime.SpecifyKind(utcNow + EarlyTriggerTolerance, DateTimeKind.Utc);
            Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(adjustedUtc, timeZone));
            WeekStart = Today.AddDays(-(((int)Today.DayOfWeek + 6) % 7));

            // 月份一律以台灣時間切分，和月結、投票撤銷的規則相同
            MonthStartUtc = VoteTrust.MonthStartUtc(adjustedUtc);
            Month = MonthlyCloseService.ToTaiwanMonth(MonthStartUtc);
        }

        /// <summary>今天（伺服器時間）</summary>
        public DateOnly Today { get; }

        /// <summary>這一週的星期一（伺服器時間）</summary>
        public DateOnly WeekStart { get; }

        /// <summary>這個月的 1 日（台灣時間）</summary>
        public DateOnly Month { get; }

        /// <summary>每日快照要寫入的日期：剛結束的那一天</summary>
        public DateOnly SnapshotDate => Today.AddDays(-1);

        /// <summary>今天 00:00 的 UTC 時間</summary>
        public DateTime TodayStartUtc => ToUtc(Today);

        /// <summary>這一週星期一 00:00 的 UTC 時間</summary>
        public DateTime WeekStartUtc => ToUtc(WeekStart);

        /// <summary>這個月 1 日 00:00 的 UTC 時間</summary>
        public DateTime MonthStartUtc { get; }

        /// <summary>
        /// 某一天 00:00（伺服器時間）的 UTC 時間
        /// </summary>
        private DateTime ToUtc(DateOnly date) =>
            TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), _timeZone);
    }
}
