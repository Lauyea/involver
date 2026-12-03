using System;

namespace InvolverTest.Infrastructure
{
    /// <summary>
    /// 測試用的固定時間與時區
    /// </summary>
    /// <param name="utcNow">現在時間（UTC）</param>
    /// <param name="localTimeZone">伺服器時區；null 時為台灣時區（+8，沒有日光節約時間）</param>
    public sealed class FixedTimeProvider(DateTimeOffset utcNow, TimeZoneInfo? localTimeZone = null) : TimeProvider
    {
        /// <summary>
        /// 台灣時區（+8）。不依賴執行測試的電腦有沒有安裝時區資料
        /// </summary>
        public static readonly TimeZoneInfo Taiwan = TimeZoneInfo.CreateCustomTimeZone("Test Taiwan", TimeSpan.FromHours(8), "Taiwan", "Taiwan");

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => utcNow;

        /// <inheritdoc />
        public override TimeZoneInfo LocalTimeZone => localTimeZone ?? Taiwan;
    }
}
