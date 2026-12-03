using System;

using Involver.Models.ViewModels;

using NUnit.Framework;

namespace InvolverTest.Models
{
    /// <summary>
    /// Issue #270：新增／編輯章節時的發布方式
    /// </summary>
    [TestFixture]
    public class EpisodePublishFormTests
    {
        /// <summary>
        /// 台灣時間 2026/12/02 12:00
        /// </summary>
        private static readonly DateTime NowUtc = new(2026, 12, 2, 4, 0, 0, DateTimeKind.Utc);

        [Test]
        public void TryGetPublishAt_WhenImmediate_ReturnsNull()
        {
            var form = new EpisodePublishForm { Schedule = false, ScheduledAt = new DateTime(2020, 1, 1) };

            Assert.Multiple(() =>
            {
                Assert.That(form.TryGetPublishAt(NowUtc, out var publishAt, out var error), Is.True);
                Assert.That(publishAt, Is.Null, "立即發布時忽略表單上的時間");
                Assert.That(error, Is.Null);
            });
        }

        [Test]
        public void TryGetPublishAt_WithFutureTaiwanTime_ReturnsUtc()
        {
            var form = new EpisodePublishForm { Schedule = true, ScheduledAt = new DateTime(2026, 12, 4, 20, 0, 30) };

            Assert.Multiple(() =>
            {
                Assert.That(form.TryGetPublishAt(NowUtc, out var publishAt, out _), Is.True);
                Assert.That(publishAt, Is.EqualTo(new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc)), "台灣時間減 8 小時，秒數捨去");
            });
        }

        [Test]
        public void TryGetPublishAt_WithPastTime_ReturnsError()
        {
            var form = new EpisodePublishForm { Schedule = true, ScheduledAt = new DateTime(2026, 12, 2, 11, 59, 0) };

            Assert.Multiple(() =>
            {
                Assert.That(form.TryGetPublishAt(NowUtc, out var publishAt, out var error), Is.False);
                Assert.That(publishAt, Is.Null);
                Assert.That(error, Is.Not.Empty);
            });
        }

        [Test]
        public void TryGetPublishAt_MoreThanOneYearAhead_ReturnsError()
        {
            var form = new EpisodePublishForm { Schedule = true, ScheduledAt = new DateTime(2027, 12, 3, 12, 0, 0) };

            Assert.That(form.TryGetPublishAt(NowUtc, out _, out _), Is.False);
        }

        [Test]
        public void TryGetPublishAt_WhenScheduledWithoutTime_ReturnsError()
        {
            var form = new EpisodePublishForm { Schedule = true };

            Assert.Multiple(() =>
            {
                Assert.That(form.TryGetPublishAt(NowUtc, out _, out var error), Is.False);
                Assert.That(error, Is.Not.Empty);
            });
        }
    }
}
