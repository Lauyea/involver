using System;
using System.Globalization;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    [TestFixture]
    public class TimePeriodHelperTests
    {
        [TestCase("00:00:00", "剛剛")]
        [TestCase("00:00:29", "剛剛")]
        [TestCase("00:00:30", "1分鐘前")]
        [TestCase("00:03:00", "3分鐘前")]
        [TestCase("00:59:29", "59分鐘前")]
        [TestCase("00:59:30", "1小時前")]
        [TestCase("01:00:00", "1小時前")]
        [TestCase("01:00:01", "1小時前")]
        [TestCase("01:30:00", "2小時前")]
        [TestCase("23:00:00", "23小時前")]
        [TestCase("23:00:01", "1天前")]
        [TestCase("23:59:59", "1天前")]
        [TestCase("1.00:00:00", "1天前")]
        [TestCase("1.23:59:59", "1天前")]
        [TestCase("2.00:00:00", "2天前")]
        [TestCase("29.00:00:00", "29天前")]
        [TestCase("30.00:00:00", "1個月前")]
        [TestCase("364.00:00:00", "12個月前")]
        [TestCase("365.00:00:00", "1年前")]
        public void Get_AtUnitBoundary_ReturnsExpectedText(string elapsed, string expected)
        {
            // Arrange
            DateTime now = new(2026, 1, 1, 12, 0, 0);
            DateTime time = now - TimeSpan.Parse(elapsed, CultureInfo.InvariantCulture);

            // Act
            string result = TimePeriodHelper.Get(time, now);

            // Assert
            Assert.That(result, Is.EqualTo(expected));
        }

        /// <summary>
        /// 相對時間依實際經過的天數計算，不是依日曆的月份：3 月往前一個月只有 28 或 29 天，還不到「1個月前」
        /// </summary>
        /// <param name="time">要顯示的時間</param>
        /// <param name="now">當作現在的時間</param>
        /// <param name="expected">預期的文字</param>
        [TestCase("2027-02-15T12:00:00", "2027-03-15T12:00:00", "28天前", TestName = "{m}(平年 3 月往前一個月)")]
        [TestCase("2028-02-15T12:00:00", "2028-03-15T12:00:00", "29天前", TestName = "{m}(閏年 3 月往前一個月)")]
        [TestCase("2027-02-28T12:00:00", "2027-03-30T12:00:00", "1個月前", TestName = "{m}(平年 2 月底到 3 月 30 日)")]
        [TestCase("2026-11-15T12:00:00", "2026-12-15T12:00:00", "1個月前", TestName = "{m}(小月往前一個月)")]
        [TestCase("2026-12-15T12:00:00", "2027-01-15T12:00:00", "1個月前", TestName = "{m}(跨年往前一個月)")]
        [TestCase("2026-12-31T23:59:00", "2027-01-01T00:00:00", "1分鐘前", TestName = "{m}(跨年的 1 分鐘)")]
        [TestCase("2027-02-28T12:00:00", "2027-03-01T12:00:00", "1天前", TestName = "{m}(平年 2 月底到 3 月 1 日)")]
        [TestCase("2028-02-28T12:00:00", "2028-03-01T12:00:00", "2天前", TestName = "{m}(閏年 2 月 28 日到 3 月 1 日)")]
        [TestCase("2026-03-15T12:00:00", "2027-03-15T12:00:00", "1年前", TestName = "{m}(平年往前一年)")]
        [TestCase("2027-03-15T12:00:00", "2028-03-15T12:00:00", "1年前", TestName = "{m}(跨閏日往前一年)")]
        [TestCase("2025-03-15T12:00:00", "2028-03-15T12:00:00", "3年前", TestName = "{m}(跨閏日往前三年)")]
        public void Get_AcrossCalendarBoundary_CountsElapsedTime(string time, string now, string expected)
        {
            // Act
            string result = TimePeriodHelper.Get(
                DateTime.Parse(time, CultureInfo.InvariantCulture),
                DateTime.Parse(now, CultureInfo.InvariantCulture));

            // Assert
            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void Get_WithoutNow_UsesCurrentTime()
        {
            // Arrange：取 2 天和 3 天的正中間，執行花的時間與日期都不影響結果
            DateTime time = DateTime.Now.AddDays(-2.5);

            // Act
            string result = TimePeriodHelper.Get(time);

            // Assert
            Assert.That(result, Is.EqualTo("2天前"));
        }
    }
}
