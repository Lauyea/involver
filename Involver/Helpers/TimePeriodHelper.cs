namespace Involver.Helpers
{
    /// <summary>
    /// 把時間轉成相對於現在的文字，例如「3分鐘前」
    /// </summary>
    public static class TimePeriodHelper
    {
        /// <summary>
        /// 取得某個時間距離現在多久的文字
        /// </summary>
        /// <param name="time">要顯示的時間（本地時間）</param>
        /// <returns>相對時間，例如「剛剛」、「3分鐘前」、「2天前」</returns>
        public static string Get(DateTime time) => Get(time, DateTime.Now);

        /// <summary>
        /// 取得某個時間距離指定的現在時間多久的文字
        /// </summary>
        /// <param name="time">要顯示的時間</param>
        /// <param name="now">當作現在的時間，和 <paramref name="time"/> 使用相同的時區</param>
        /// <returns>相對時間，例如「剛剛」、「3分鐘前」、「2天前」</returns>
        public static string Get(DateTime time, DateTime now)
        {
            TimeSpan period = now - time;

            decimal hours = (decimal)period.TotalHours;

            // 超過 23 小時就用「天」顯示，未滿 24 小時的 period.Days 是 0，要算成 1 天
            decimal days = Math.Max(period.Days, 1);

            string periodString;

            if (hours > 24 - 1)
            {
                if (days > 365 - 1)
                {
                    decimal years = days / 365;

                    years = decimal.Round(years, MidpointRounding.AwayFromZero);

                    periodString = $"{years}年前";

                    return periodString;
                }

                if (days > 30 - 1)
                {
                    decimal months = days / 30;

                    months = decimal.Round(months, MidpointRounding.AwayFromZero);

                    periodString = $"{months}個月前";

                    return periodString;
                }

                days = decimal.Round(days, MidpointRounding.AwayFromZero);

                periodString = $"{days}天前";

                return periodString;
            }
            else
            {
                if (hours > 1)
                {
                    hours = decimal.Round(hours, MidpointRounding.AwayFromZero);

                    periodString = $"{hours}小時前";

                    return periodString;
                }
                else
                {
                    decimal minutes = (decimal)period.TotalMinutes;

                    minutes = decimal.Round(minutes, MidpointRounding.AwayFromZero);

                    if (minutes == 0)
                    {
                        return "剛剛";
                    }

                    if (minutes == 60)
                    {
                        return "1小時前";
                    }

                    periodString = $"{minutes}分鐘前";

                    return periodString;
                }
            }
        }
    }
}