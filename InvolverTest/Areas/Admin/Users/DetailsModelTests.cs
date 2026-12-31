using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;

using Involver.Areas.Admin.Pages.Users;
using Involver.Authorization.Admin;
using Involver.Services.Admin;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Areas.Admin.Users
{
    /// <summary>
    /// 後台用戶詳細資料（/Admin/Users/Details）：撥款紀錄依撥款權限顯示、有管理角色的用戶不能直接封鎖
    /// </summary>
    [TestFixture]
    public class DetailsModelTests
    {
        private const string TargetId = "target";
        private const int RecentLogCount = 10;

        private SqliteTestDatabase _database = null!;
        private ServiceProvider _provider = null!;
        private IAuthorizationService _authorizationService = null!;
        private IAdminAuditService _auditService = null!;
        private IVoteRevocationService _voteRevocation = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using (var context = _database.CreateContext())
            {
                context.Users.Add(new InvolverUser { Id = TargetId, UserName = TargetId });
                context.Profiles.Add(new Profile { ProfileID = TargetId, UserName = TargetId, SeqNo = 1 });

                // 最新的一筆是撥款，之前有剛好補滿一頁的其他紀錄
                var now = DateTime.UtcNow;
                context.AdminAuditLogs.Add(CreateLog(AdminAuditAction.PayoutMarkedPaid, now));
                context.AdminAuditLogs.AddRange(Enumerable.Range(1, RecentLogCount)
                    .Select(i => CreateLog(AdminAuditAction.ProfessionalGranted, now.AddMinutes(-i))));
                context.SaveChanges();
            }

            // 使用網站實際的 policy 設定
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization(AdminPolicies.Configure);
            _provider = services.BuildServiceProvider();
            _authorizationService = _provider.GetRequiredService<IAuthorizationService>();

            _auditService = Substitute.For<IAdminAuditService>();
            _voteRevocation = Substitute.For<IVoteRevocationService>();
            _voteRevocation.RestoreAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
                .Returns(new VoteRevocationResult(0, 0, 0));
            _voteRevocation.ClearReceivedCalls();
        }

        [TearDown]
        public void TearDown()
        {
            _provider.Dispose();
            _database.Dispose();
        }

        [TestCase("ProfileManagers")]
        [TestCase("ProfileAdministrators")]
        public async Task OnGetAsync_WithoutPayoutRole_ExcludesPayoutLogs(string role)
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, role);

            var result = await page.OnGetAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(page.RecentLogs.Select(l => l.Action), Has.None.EqualTo(AdminAuditAction.PayoutMarkedPaid));
            // 其他紀錄照常顯示，筆數也補滿
            Assert.That(page.RecentLogs, Has.Count.EqualTo(RecentLogCount));
        }

        [TestCase("ProfitSharingManagers")]
        [TestCase("ProfitSharingAdministrators")]
        public async Task OnGetAsync_WithPayoutRole_IncludesPayoutLogs(string payoutRole)
        {
            using var context = _database.CreateContext();
            var page = CreatePage(context, "ProfileManagers", payoutRole);

            await page.OnGetAsync(CancellationToken.None);

            Assert.That(page.RecentLogs, Has.Count.EqualTo(RecentLogCount));
            Assert.That(page.RecentLogs[0].Action, Is.EqualTo(AdminAuditAction.PayoutMarkedPaid));
        }

        [TestCase(null, false, true)]
        [TestCase("NovelManagers", false, false)]
        [TestCase("ProfileAdministrators", false, false)]
        [TestCase("NovelManagers", true, false)]
        public async Task OnPostSetBannedAsync_ByTargetRole_RefusesToBanOnlyAdmins(string? targetRole, bool isBanned, bool expected)
        {
            using (var setup = _database.CreateContext())
            {
                await setup.Profiles.ExecuteUpdateAsync(s => s.SetProperty(p => p.Banned, isBanned));
                if (targetRole != null)
                {
                    setup.Roles.Add(new IdentityRole(targetRole) { Id = targetRole });
                    setup.UserRoles.Add(new IdentityUserRole<string> { UserId = TargetId, RoleId = targetRole });
                    await setup.SaveChangesAsync();
                }
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context, "ProfileManagers");

            var result = await page.OnPostSetBannedAsync(!isBanned, CancellationToken.None);

            // 已經被封鎖的管理者仍然可以解除
            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            using var check = _database.CreateContext();
            Assert.That((await check.Profiles.SingleAsync()).Banned, Is.EqualTo(expected));
            Assert.That(page.StatusMessage!.StartsWith("錯誤", StringComparison.Ordinal), Is.EqualTo(!expected && !isBanned));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OnPostSetBannedAsync_WhenAlreadyInTargetState_ChangesNothing(bool banned)
        {
            using (var setup = _database.CreateContext())
            {
                await setup.Profiles.ExecuteUpdateAsync(s => s.SetProperty(p => p.Banned, banned));
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context, "ProfileManagers");
            page.RevokeVotes = true;

            await page.OnPostSetBannedAsync(banned, CancellationToken.None);

            using var check = _database.CreateContext();
            Assert.That((await check.Profiles.SingleAsync()).Banned, Is.EqualTo(banned));
            Assert.That(page.StatusMessage, Does.Contain("沒有變更"));
            Assert.That(_auditService.ReceivedCalls(), Is.Empty);
            Assert.That(_voteRevocation.ReceivedCalls(), Is.Empty);
        }

        [Test]
        public async Task OnPostSetBannedAsync_WithoutTargetState_KeepsUserBanned()
        {
            using (var setup = _database.CreateContext())
            {
                await setup.Profiles.ExecuteUpdateAsync(s => s.SetProperty(p => p.Banned, true));
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context, "ProfileManagers");

            await page.OnPostSetBannedAsync(null, CancellationToken.None);

            using var check = _database.CreateContext();
            Assert.That((await check.Profiles.SingleAsync()).Banned, Is.True);
            Assert.That(page.StatusMessage, Does.StartWith("錯誤"));
        }

        [TestCase(false, true, 1)]
        [TestCase(true, true, 0)]
        [TestCase(true, false, 1)]
        [TestCase(false, false, 0)]
        public async Task OnPostSetProfessionalAsync_WithTargetState_ChangesOnlyWhenDifferent(bool current, bool target, int auditCount)
        {
            using (var setup = _database.CreateContext())
            {
                await setup.Profiles.ExecuteUpdateAsync(s => s.SetProperty(p => p.Professional, current));
            }

            using var context = _database.CreateContext();
            var page = CreatePage(context, "ProfileManagers");

            await page.OnPostSetProfessionalAsync(target, CancellationToken.None);

            using var check = _database.CreateContext();
            Assert.That((await check.Profiles.SingleAsync()).Professional, Is.EqualTo(target));
            Assert.That(_auditService.ReceivedCalls().Count(), Is.EqualTo(auditCount));
        }

        /// <summary>
        /// 建立一筆對 <see cref="TargetId"/> 的管理操作紀錄
        /// </summary>
        /// <param name="action">動作</param>
        /// <param name="createdAt">時間（UTC）</param>
        /// <returns>紀錄</returns>
        private static AdminAuditLog CreateLog(AdminAuditAction action, DateTime createdAt) => new()
        {
            ActorProfileId = "actor",
            ActorUserName = "actor",
            Action = action,
            TargetType = "User",
            TargetId = TargetId,
            CreatedAt = createdAt,
        };

        /// <summary>
        /// 建立以指定角色登入的頁面
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="roles">登入者的角色</param>
        /// <returns>頁面</returns>
        private DetailsModel CreatePage(ApplicationDbContext context, params string[] roles)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            var roleManager = Substitute.For<RoleManager<IdentityRole>>(
                Substitute.For<IRoleStore<IdentityRole>>(), null, null, null, null);

            var signInManager = Substitute.For<SignInManager<InvolverUser>>(
                userManager, Substitute.For<IHttpContextAccessor>(), Substitute.For<IUserClaimsPrincipalFactory<InvolverUser>>(), null, null, null, null);

            return new DetailsModel(
                context,
                userManager,
                roleManager,
                signInManager,
                _authorizationService,
                _auditService,
                _voteRevocation)
            {
                Id = TargetId,
                PageContext = new PageContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), "Test")),
                    },
                },
            };
        }
    }
}
