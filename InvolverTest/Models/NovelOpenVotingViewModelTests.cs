using System;

using DataAccess.Common;

using Involver.Models.ViewModels;

using NUnit.Framework;

namespace InvolverTest.Models
{
    /// <summary>
    /// Issue #296：作品頁「投票進行中」卡片的文字
    /// </summary>
    [TestFixture]
    public class NovelOpenVotingViewModelTests
    {
        private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0);

        [Test]
        public void Create_TimeLimitedVoting_ShowsRemainingTimeAndParticipants()
        {
            var card = Create(LimitType.Time, deadLine: Now.AddDays(2).AddHours(1), totalNumber: 4, openCount: 3);

            Assert.Multiple(() =>
            {
                Assert.That(card.Remaining, Is.EqualTo("剩 3 天"));
                Assert.That(card.RemainingIcon, Is.EqualTo("fa-hourglass-half"));
                Assert.That(card.Participants, Is.EqualTo(4));
                Assert.That(card.Urgent, Is.False);
                Assert.That(card.MoreCount, Is.EqualTo(2), "其餘的投票只顯示場數");
            });
        }

        [Test]
        public void Create_DeadLineWithin24Hours_IsUrgent()
        {
            var card = Create(LimitType.Time, deadLine: Now.AddHours(5));

            Assert.That(card.Urgent, Is.True);
        }

        [Test]
        public void Create_NumberLimitedVoting_DoesNotRepeatParticipants()
        {
            var card = Create(LimitType.Number, numberLimit: 20, totalNumber: 3);

            Assert.Multiple(() =>
            {
                Assert.That(card.Remaining, Is.EqualTo("3 / 20 人"));
                Assert.That(card.RemainingIcon, Is.EqualTo("fa-users"));
                Assert.That(card.Participants, Is.Null, "剩餘進度已經是人數，不再另外顯示參與人數");
                Assert.That(card.Urgent, Is.False);
            });
        }

        [Test]
        public void Create_ValueLimitedVoting_ShowsCoinsAndParticipants()
        {
            var card = Create(LimitType.Value, coinLimit: 500, totalCoins: 120, totalNumber: 6);

            Assert.Multiple(() =>
            {
                Assert.That(card.Remaining, Is.EqualTo("120 / 500 In 幣"));
                Assert.That(card.RemainingIcon, Is.EqualTo("fa-coins"), "限值投票的進度是 In 幣，不是時間");
                Assert.That(card.Participants, Is.EqualTo(6));
            });
        }

        [Test]
        public void Create_OnlyOneOpenVoting_MoreCountIsZero()
        {
            var card = Create(LimitType.Number, numberLimit: 10, openCount: 1);

            Assert.That(card.MoreCount, Is.Zero);
        }

        /// <summary>
        /// 用固定的投票標題、章節與現在時間組出卡片，只變動要測的欄位
        /// </summary>
        private static NovelOpenVotingViewModel Create(
            LimitType limit,
            DateTime? deadLine = null,
            int totalNumber = 0,
            int? numberLimit = null,
            int totalCoins = 0,
            int? coinLimit = null,
            int openCount = 1) =>
            NovelOpenVotingViewModel.Create(1, "主角下一步", 2, "第一章", limit, deadLine, totalNumber, numberLimit, totalCoins, coinLimit, openCount, Now);
    }
}
