using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Services.RoutineWork;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 任務重置：這個週期領過獎勵的旗標不重置。用網站的 <see cref="MissionService"/> 實際完成任務，
    /// 網站改了流水帳的備註而這裡沒跟著改時，測試會失敗
    /// </summary>
    [TestFixture]
    public class MissionResetServiceTests
    {
        private const string UserId = "user";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = UserId });
            context.Profiles.Add(new Profile { ProfileID = UserId, UserName = UserId, SeqNo = 1, Missions = new Missions { ProfileID = UserId } });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database?.Dispose();
        }

        /// <summary>
        /// 用網站的服務完成任務
        /// </summary>
        private async Task<bool> CompleteAsync(MissionType mission)
        {
            using var context = _database.CreateContext();
            return await new MissionService(context, new CoinService(context)).CompleteAsync(UserId, mission);
        }

        /// <summary>
        /// 完成所有每週任務
        /// </summary>
        private async Task CompleteAllWeeklyAsync()
        {
            foreach (var mission in Enum.GetValues<MissionType>().Where(m => m != MissionType.DailyLogin))
            {
                Assert.That(await CompleteAsync(mission), Is.True);
            }
        }

        /// <summary>
        /// 讀取目前的任務旗標
        /// </summary>
        private async Task<Missions> GetMissionsAsync()
        {
            using var context = _database.CreateContext();
            return await context.Missions.AsNoTracking().SingleAsync();
        }

        /// <summary>
        /// 重置每日登入任務
        /// </summary>
        private async Task<int> ResetDailyAsync(DateTime dayStartUtc)
        {
            using var context = _database.CreateContext();
            return await new MissionResetService(context).ResetDailyAsync(dayStartUtc);
        }

        /// <summary>
        /// 重置每週任務
        /// </summary>
        private async Task<int> ResetWeeklyAsync(DateTime weekStartUtc)
        {
            using var context = _database.CreateContext();
            return await new MissionResetService(context).ResetWeeklyAsync(weekStartUtc);
        }

        [Test]
        public async Task ResetDailyAsync_WhenRewardedBeforeToday_ResetsFlag()
        {
            await CompleteAsync(MissionType.DailyLogin);

            var rows = await ResetDailyAsync(DateTime.UtcNow.AddHours(1));

            Assert.That(rows, Is.EqualTo(1));
            Assert.That((await GetMissionsAsync()).DailyLogin, Is.False);
        }

        [Test]
        public async Task ResetDailyAsync_WhenAlreadyRewardedToday_DoesNotAllowSecondReward()
        {
            await CompleteAsync(MissionType.DailyLogin);

            var rows = await ResetDailyAsync(DateTime.UtcNow.AddHours(-1));

            Assert.That(rows, Is.Zero);
            Assert.That(await CompleteAsync(MissionType.DailyLogin), Is.False, "同一天重跑不能再領一次");
        }

        [Test]
        public async Task ResetDailyAsync_DoesNotTouchWeeklyMissions()
        {
            await CompleteAllWeeklyAsync();

            await ResetDailyAsync(DateTime.UtcNow.AddHours(1));

            Assert.That((await GetMissionsAsync()).WatchArticle, Is.True);
        }

        [Test]
        public async Task ResetWeeklyAsync_WhenAllRewardedBeforeThisWeek_ResetsEveryWeeklyFlagOnly()
        {
            await CompleteAllWeeklyAsync();
            await CompleteAsync(MissionType.DailyLogin);

            var rows = await ResetWeeklyAsync(DateTime.UtcNow.AddHours(1));

            var missions = await GetMissionsAsync();
            Assert.Multiple(() =>
            {
                Assert.That(rows, Is.EqualTo(7));
                Assert.That(missions.WatchArticle || missions.Vote || missions.LeaveComment || missions.ViewAnnouncement
                    || missions.ShareCreation || missions.BeAgreed || missions.CompleteOtherMissions, Is.False);
                Assert.That(missions.DailyLogin, Is.True);
            });
        }

        [Test]
        public async Task ResetWeeklyAsync_WhenAllRewardedThisWeek_ResetsNothing()
        {
            await CompleteAllWeeklyAsync();

            var rows = await ResetWeeklyAsync(DateTime.UtcNow.AddHours(-1));

            Assert.That(rows, Is.Zero, "流水帳的備註要和網站的 MissionService 一致，包含全勤獎勵");
        }

        [Test]
        public async Task ResetWeeklyAsync_WhenLate_ResetsOnlyMissionsNotRewardedThisWeek()
        {
            // 上週完成的任務沒有在星期一重置，這週又完成了另一個任務，隔天才補跑
            using (var context = _database.CreateContext())
            {
                await context.Missions.ExecuteUpdateAsync(s => s.SetProperty(m => m.WatchArticle, true));
            }

            await CompleteAsync(MissionType.Vote);

            await ResetWeeklyAsync(DateTime.UtcNow.AddHours(-1));

            var missions = await GetMissionsAsync();
            Assert.That(missions.WatchArticle, Is.False);
            Assert.That(missions.Vote, Is.True);
        }
    }
}
