using System;

using DataAccess.Services.RoutineWork;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 排程這次執行屬於哪個週期
    /// </summary>
    [TestFixture]
    public class RoutineClockTests
    {
        private static readonly TimeZoneInfo Taipei = TimeZoneInfo.CreateCustomTimeZone("Taipei", TimeSpan.FromHours(8), "Taipei", "Taipei");

        // 2027-01-01 是星期五，那一週的星期一是 2026-12-28
        [TestCase("2026-12-31T16:00:02", "2027-01-01", "2026-12-28", "2027-01-01", TestName = "Constructor_AtTaiwanMidnight_UsesNewDayAndMonth")]
        [TestCase("2026-12-31T15:59:59.9", "2027-01-01", "2026-12-28", "2027-01-01", TestName = "Constructor_WhenTriggeredSlightlyEarly_UsesNewDayAndMonth")]
        [TestCase("2026-12-31T15:59:50", "2026-12-31", "2026-12-28", "2026-12-01", TestName = "Constructor_TenSecondsBeforeMidnight_StillUsesOldDay")]
        [TestCase("2027-01-01T15:30:00", "2027-01-01", "2026-12-28", "2027-01-01", TestName = "Constructor_WhenRerunLaterSameDay_UsesSamePeriods")]
        [TestCase("2027-01-03T16:00:05", "2027-01-04", "2027-01-04", "2027-01-01", TestName = "Constructor_OnMonday_StartsNewWeek")]
        [TestCase("2027-01-03T02:00:00", "2027-01-03", "2026-12-28", "2027-01-01", TestName = "Constructor_OnSunday_BelongsToPreviousMonday")]
        public void Constructor_ReturnsExpectedPeriods(string utc, string today, string weekStart, string month)
        {
            var clock = new RoutineClock(DateTime.Parse(utc), Taipei);

            Assert.Multiple(() =>
            {
                Assert.That(clock.Today, Is.EqualTo(DateOnly.Parse(today)));
                Assert.That(clock.SnapshotDate, Is.EqualTo(DateOnly.Parse(today).AddDays(-1)));
                Assert.That(clock.WeekStart, Is.EqualTo(DateOnly.Parse(weekStart)));
                Assert.That(clock.Month, Is.EqualTo(DateOnly.Parse(month)));
                Assert.That(clock.TodayStartUtc, Is.EqualTo(DateTime.Parse(today).AddHours(-8)));
                Assert.That(clock.WeekStartUtc, Is.EqualTo(DateTime.Parse(weekStart).AddHours(-8)));
                Assert.That(clock.MonthStartUtc, Is.EqualTo(DateTime.Parse(month).AddHours(-8)));
            });
        }
    }
}
