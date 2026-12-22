using System;
using System.Globalization;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    [TestFixture]
    public class TimePeriodHelperTests
    {


        [SetUp]
        public void SetUp()
        {

        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_MonthAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddMonths(-1);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1個月前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_12MonthAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddMonths(-12);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1年前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_YearAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddYears(-1);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1年前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_3YearAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddYears(-3);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("3年前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_MinuteAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddMinutes(-1);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1分鐘前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_60MinuteAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddMinutes(-60);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1小時前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_HourAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddHours(-1);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1小時前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_24HourAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddHours(-24);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1天前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_DayAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddDays(-1);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1天前" == result);
        }

        [Test]
        public void Get_StateUnderTest_ExpectedBehavior_30DayAgo()
        {
            // Arrange
            DateTime time = DateTime.Now.AddDays(-30);

            // Act
            var result = TimePeriodHelper.Get(
                time);

            // Assert
            Assert.That("1個月前" == result);
        }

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
    }
}