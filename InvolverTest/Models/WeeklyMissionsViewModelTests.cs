using System.Linq;

using DataAccess.Models;

using Involver.Models.ViewModels.Profiles;

using NUnit.Framework;

namespace InvolverTest.Models
{
    /// <summary>
    /// Issue #300：成就頁上的每週任務區塊
    /// </summary>
    [TestFixture]
    public class WeeklyMissionsViewModelTests
    {
        /// <summary>
        /// 還沒有任務資料時，全部視為未完成，一般任務仍是 7 項
        /// </summary>
        [Test]
        public void From_WhenMissionsIsNull_ReturnsAllNotDone()
        {
            var vm = WeeklyMissionsViewModel.From(null);

            Assert.That(vm.Items, Has.Count.EqualTo(8));
            Assert.That(vm.Items.Any(i => i.Done), Is.False);
            Assert.That(vm.Count, Is.EqualTo(7));
            Assert.That(vm.DoneCount, Is.Zero);
        }

        /// <summary>
        /// 已完成數只算一般任務，不算全勤獎勵；全勤獎勵排在最後
        /// </summary>
        [Test]
        public void From_WithBonusDone_DoneCountExcludesBonus()
        {
            var missions = new Missions
            {
                ProfileID = "user",
                WatchArticle = true,
                Vote = true,
                CompleteOtherMissions = true,
            };

            var vm = WeeklyMissionsViewModel.From(missions);

            Assert.That(vm.DoneCount, Is.EqualTo(2));
            Assert.That(vm.Items[^1].IsBonus, Is.True);
            Assert.That(vm.Items[^1].Done, Is.True);
            Assert.That(vm.Items.Count(i => i.IsBonus), Is.EqualTo(1));
        }

        /// <summary>
        /// 任務名稱取自 Missions 屬性的 Display 名稱
        /// </summary>
        [Test]
        public void From_WithMissions_UsesDisplayNames()
        {
            var vm = WeeklyMissionsViewModel.From(new Missions { ProfileID = "user", ShareCreation = true });

            var share = vm.Items[4];
            Assert.That(share.Label, Is.EqualTo("分享一次作品或投票"));
            Assert.That(share.Done, Is.True);
        }
    }
}
