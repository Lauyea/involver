using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.StatisticalData;

using Involver.Authorization.Article;
using Involver.Authorization.Comment;
using Involver.Authorization.Message;
using Involver.Authorization.Novel;
using Involver.Authorization.Payment;
using Involver.Authorization.Profile;
using Involver.Authorization.ProfitSharing;
using Involver.Authorization.Voting;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Involver.Data
{
    public class SeedData
    {
        /// <summary>
        /// 建立管理員與管理者的測試帳號和角色
        /// </summary>
        /// <param name="serviceProvider">服務提供者</param>
        /// <param name="testUserPw">測試帳號的密碼</param>
        /// <param name="cancellationToken">取消權杖</param>
        public static async Task InitializeAsync(IServiceProvider serviceProvider, string testUserPw, CancellationToken cancellationToken = default)
        {
            using (var context = new ApplicationDbContext(
                serviceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>()))
            {
                var userName = "admin@involver.tw";
                var adminID = await EnsureUserAsync(serviceProvider, testUserPw, userName, cancellationToken);
                await EnsureProfileAsync(context, userName, adminID, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Comments.CommentAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Articles.ArticleAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Novels.NovelAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Messages.MessageAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Votings.VotingAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Profiles.ProfileAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, Payments.PaymentAdministratorsRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, adminID, ProfitSharings.ProfitSharingAdministratorsRole, cancellationToken);

                userName = "manager@involver.tw";
                // allowed user can create and edit contacts that they create
                var managerID = await EnsureUserAsync(serviceProvider, testUserPw, userName, cancellationToken);
                await EnsureProfileAsync(context, userName, managerID, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Comments.CommentManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Articles.ArticleManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Novels.NovelManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Messages.MessageManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Votings.VotingManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Profiles.ProfileManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, Payments.PaymentManagersRole, cancellationToken);
                await EnsureRoleAsync(serviceProvider, managerID, ProfitSharings.ProfitSharingManagersRole, cancellationToken);
            }
        }

        /// <summary>
        /// 帳號不存在時建立
        /// </summary>
        /// <param name="serviceProvider">服務提供者</param>
        /// <param name="testUserPw">測試帳號的密碼</param>
        /// <param name="userName">用戶名，同時當作 Email</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>使用者 ID</returns>
        private static async Task<string> EnsureUserAsync(IServiceProvider serviceProvider,
                                                         string testUserPw, string userName, CancellationToken cancellationToken)
        {
            var userManager = serviceProvider.GetService<UserManager<InvolverUser>>();

            var user = await userManager.FindByNameAsync(userName);
            if (user == null)
            {
                user = new InvolverUser
                {
                    UserName = userName,
                    Email = userName,
                    EmailConfirmed = true
                };
                await userManager.CreateAsync(user, testUserPw);
            }

            if (user == null)
            {
                throw new Exception("The password is probably not strong enough!");
            }

            return user.Id;
        }

        /// <summary>
        /// 會員資料不存在時建立
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="userName">用戶名</param>
        /// <param name="id">使用者 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        private static async Task EnsureProfileAsync(ApplicationDbContext context, string userName, string id, CancellationToken cancellationToken)
        {
            var userID = await context.Profiles.FirstOrDefaultAsync(u => u.ProfileID == id, cancellationToken);
            if (userID == null)
            {
                Profile profile = new Profile
                {
                    ProfileID = id,
                    UserName = userName,
                    RealCoins = 300,
                    EnrollmentDate = DateTime.Now,
                    LastTimeLogin = DateTime.Now,
                    Professional = false,
                    Prime = true,
                    Banned = false,
                    Missions = new Missions() { ProfileID = id },
                    Achievements = new List<Achievement>()
                };
                context.Profiles.Add(profile);
                await context.SaveChangesAsync(cancellationToken);
            }
        }

        /// <summary>
        /// 角色不存在時建立，並把使用者加入角色
        /// </summary>
        /// <param name="serviceProvider">服務提供者</param>
        /// <param name="uid">使用者 ID</param>
        /// <param name="role">角色名稱</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>加入角色的結果</returns>
        private static async Task<IdentityResult> EnsureRoleAsync(IServiceProvider serviceProvider,
                                                                  string uid, string role, CancellationToken cancellationToken)
        {
            IdentityResult result = null;
            var roleManager = serviceProvider.GetService<RoleManager<IdentityRole>>();

            if (roleManager == null)
            {
                throw new Exception("roleManager null");
            }

            if (!await roleManager.RoleExistsAsync(role))
            {
                result = await roleManager.CreateAsync(new IdentityRole(role));
            }

            var userManager = serviceProvider.GetService<UserManager<InvolverUser>>();

            var user = await userManager.FindByIdAsync(uid);

            if (user == null)
            {
                throw new Exception("The testUserPw password was probably not strong enough!");
            }

            result = await userManager.AddToRoleAsync(user, role);

            return result;
        }
    }
}