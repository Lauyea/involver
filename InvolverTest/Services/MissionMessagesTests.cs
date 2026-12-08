using DataAccess.Common;

using Involver.Services;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #300：完成任務的提示文字
    /// </summary>
    [TestFixture]
    public class MissionMessagesTests
    {
        /// <summary>
        /// 每週任務的訊息帶任務名稱與獎勵，並被認出是任務訊息
        /// </summary>
        [Test]
        public void Completed_WithWeeklyMission_ReturnsMissionMessage()
        {
            string message = MissionMessages.Completed(MissionType.Vote);

            Assert.That(message, Is.EqualTo($"每週任務：投一次票 已完成，獲得 {Parameters.MissionAwardCoins} 虛擬 In 幣。"));
            Assert.That(MissionMessages.IsMissionMessage(message), Is.True);
        }

        /// <summary>
        /// 每日登入不是每週任務，訊息開頭不同，仍被認出是任務訊息
        /// </summary>
        [Test]
        public void Completed_WithDailyLogin_ReturnsDailyLoginMessage()
        {
            string message = MissionMessages.Completed(MissionType.DailyLogin);

            Assert.That(message, Does.StartWith("每日登入 已完成"));
            Assert.That(MissionMessages.IsMissionMessage(message), Is.True);
        }

        /// <summary>
        /// 其他提示文字（包含空字串與 null）不附上任務連結
        /// </summary>
        [TestCase(null)]
        [TestCase("")]
        [TestCase("已記下你喜歡的分類，推薦會依此調整。")]
        [TestCase("錯誤：請選擇 1 到 3 個喜歡的分類。")]
        public void IsMissionMessage_WithOtherMessage_ReturnsFalse(string message)
        {
            Assert.That(MissionMessages.IsMissionMessage(message), Is.False);
        }
    }
}
