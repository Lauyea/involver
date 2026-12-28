using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 文章、公告與意見回饋的編輯與刪除授權。三個 handler 一起註冊，和網站實際的判斷一致
    /// </summary>
    [TestFixture]
    public class ArticleIsOwnerAuthorizationHandlerTests
    {
        private const string OwnerId = "owner";
        private const string OtherId = "other";

        private ServiceProvider _provider = null!;
        private IAuthorizationService _authorizationService = null!;

        [SetUp]
        public void SetUp()
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>())
                .Returns(call => call.Arg<ClaimsPrincipal>().FindFirstValue(ClaimTypes.NameIdentifier));

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization();
            services.AddSingleton<IAuthorizationHandler>(new ArticleIsOwnerAuthorizationHandler(userManager));
            services.AddSingleton<IAuthorizationHandler, ArticleAdministratorsAuthorizationHandler>();
            services.AddSingleton<IAuthorizationHandler, ArticleManagerAuthorizationHandler>();
            _provider = services.BuildServiceProvider();
            _authorizationService = _provider.GetRequiredService<IAuthorizationService>();
        }

        [TearDown]
        public void TearDown()
        {
            _provider.Dispose();
        }

        // 發布者目前要有文章管理角色；文章管理員可以管理所有公告；其他管理角色不算
        [TestCase(OwnerId, null, false)]
        [TestCase(OwnerId, "NovelManagers", false)]
        [TestCase(OwnerId, "ArticleManagers", true)]
        [TestCase(OwnerId, "ArticleAdministrators", true)]
        [TestCase(OtherId, null, false)]
        [TestCase(OtherId, "ArticleManagers", false)]
        [TestCase(OtherId, "ArticleAdministrators", true)]
        public async Task HandleRequirementAsync_ForAnnouncement_RequiresArticleManagementRole(string userId, string? role, bool expected)
        {
            await AssertUpdateAndDeleteAsync(ArticleType.Announcement, userId, role, expected);
        }

        // 一般文章與意見回饋：作者不需要任何角色
        [TestCase(ArticleType.General, OwnerId, null, true)]
        [TestCase(ArticleType.General, OtherId, null, false)]
        [TestCase(ArticleType.General, OtherId, "ArticleManagers", false)]
        [TestCase(ArticleType.General, OtherId, "ArticleAdministrators", true)]
        [TestCase(ArticleType.Feedback, OwnerId, null, true)]
        [TestCase(ArticleType.Feedback, OtherId, null, false)]
        public async Task HandleRequirementAsync_ForOtherTypes_AllowsOwnerWithoutRole(ArticleType type, string userId, string? role, bool expected)
        {
            await AssertUpdateAndDeleteAsync(type, userId, role, expected);
        }

        /// <summary>
        /// 檢查編輯與刪除的授權結果
        /// </summary>
        /// <param name="type">文章類型</param>
        /// <param name="userId">登入者</param>
        /// <param name="role">登入者的角色；null 為沒有角色</param>
        /// <param name="expected">預期能不能操作</param>
        private async Task AssertUpdateAndDeleteAsync(ArticleType type, string userId, string? role, bool expected)
        {
            var article = new Article { Title = "標題", Content = "內容", ProfileID = OwnerId, Type = type };
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, userId) }
                .Concat(role == null ? [] : [new Claim(ClaimTypes.Role, role)]);
            var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));

            foreach (OperationAuthorizationRequirement operation in new[] { ArticleOperations.Update, ArticleOperations.Delete })
            {
                var result = await _authorizationService.AuthorizeAsync(user, article, operation);
                Assert.That(result.Succeeded, Is.EqualTo(expected), operation.Name);
            }
        }
    }
}
