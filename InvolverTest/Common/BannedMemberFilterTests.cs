using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;

using Involver.Common;
using Involver.Controllers;
using Involver.Pages.Involvings;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 被封鎖的會員不能送出會改資料的請求；放行的入口要逐一列在這裡，新增或移除時要同時改這份清單
    /// </summary>
    [TestFixture]
    public class BannedMemberFilterTests
    {
        private const string BannedId = "banned";
        private const string MemberId = "member";

        /// <summary>
        /// 整頁或整個 controller 放行
        /// </summary>
        private static readonly string[] AllowedTypes =
        [
            // 帳號安全
            "Account.LoginModel", "Account.LoginWith2faModel", "Account.LoginWithRecoveryCodeModel", "Account.LogoutModel", "Account.ExternalLoginModel",
            "Account.RegisterModel", "Account.ForgotPasswordModel", "Account.ResetPasswordModel", "Account.ResendEmailConfirmationModel",
            "Manage.ChangePasswordModel", "Manage.SetPasswordModel", "Manage.EmailModel", "Manage.ExternalLoginsModel",
            "Manage.Disable2faModel", "Manage.EnableAuthenticatorModel", "Manage.ResetAuthenticatorModel", "Manage.GenerateRecoveryCodesModel", "Manage.TwoFactorAuthenticationModel",
            // 個人資料
            "Manage.DeletePersonalDataModel", "Manage.DownloadPersonalDataModel",
            // 刪除自己的作品
            "Novels.DeleteModel", "Episodes.DeleteModel", "Articles.DeleteModel", "Feedbacks.DeleteModel",
            // 唯讀的工具
            "Functions.MarkdownToHtmlModel",
            // 錯誤頁：表單送出出錯時以 POST 重新執行，不寫入資料
            "Pages.ErrorModel",
            // 用試閱的密碼存取，和帳號無關
            "Controllers.PreviewsApiController",
        ];

        /// <summary>
        /// 單一 action 或 handler 放行
        /// </summary>
        private static readonly string[] AllowedMethods =
        [
            // 刪除自己的內容
            "CommentsApiController.DeleteCommentAsync", "MessagesApiController.DeleteMessageAsync",
            // 只會減少影響
            "FollowsApiController.UnfollowAuthorAsync", "FollowsApiController.UnfollowNovelAsync", "NovelMembersApiController.LeaveAsync",
            "LikesApiController.UnlikeArticleAsync", "LikesApiController.UnlikeNovelAsync",
            "ContentListsApiController.DeleteListAsync", "ContentListsApiController.RemoveItemAsync", "ContentListsApiController.RemoveWatchedItemsAsync",
            "InvolveNovelModel.OnPostUnInvolveAsync", "InvolveCreatorModel.OnPostUnInvolveAsync",
            // 只影響自己
            "ContentListsApiController.AddWatchLaterItemAsync", "IndexModel.OnPostPreferencesAsync", "NotificationsModel.OnPostReadAsync", "NotificationsModel.OnPostReadAllAsync",
            "RecommendationsApiController.CreateFeedbackAsync", "RecommendationsApiController.DeleteFeedbackAsync",
            // 閱讀時自動送出
            "ViewsApiController.CreateViewAsync", "EpisodeReadsApiController.UpdateReadAsync", "SharesApiController.PostVisitAsync",
            "RecommendationsApiController.CreateImpressionsAsync", "RecommendationsApiController.CreateClickAsync",
            // 唯讀
            "ViewsController.GetBatchArticleViewsAsync", "ViewsController.GetBatchNovelViewsAsync",
            "JudgeApiController.CreateProbability", "JudgeApiController.CreateTable",
        ];

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = BannedId, UserName = BannedId });
            context.Users.Add(new InvolverUser { Id = MemberId, UserName = MemberId });
            context.Profiles.Add(new Profile { ProfileID = BannedId, UserName = BannedId, SeqNo = 1, Banned = true });
            context.Profiles.Add(new Profile { ProfileID = MemberId, UserName = MemberId, SeqNo = 2 });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(BannedId, "POST", nameof(CommentsApiController.CreateCommentAsync), true)]
        [TestCase(BannedId, "PUT", nameof(CommentsApiController.UpdateCommentAsync), true)]
        [TestCase(BannedId, "GET", nameof(CommentsApiController.GetCommentsAsync), false)]
        [TestCase(BannedId, "DELETE", nameof(CommentsApiController.DeleteCommentAsync), false)]
        [TestCase(MemberId, "POST", nameof(CommentsApiController.CreateCommentAsync), false)]
        [TestCase(null, "POST", nameof(CommentsApiController.CreateCommentAsync), false)]
        public async Task OnActionExecutionAsync_ByMemberAndMethod_RejectsOnlyBannedWrites(string? userId, string method, string action, bool rejected)
        {
            await using var context = _database.CreateContext();
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = typeof(CommentsApiController).GetTypeInfo(),
                MethodInfo = typeof(CommentsApiController).GetMethod(action)!,
            };
            var actionContext = new ActionContext(CreateHttpContext(userId, method), new RouteData(), descriptor);
            var executing = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), new object());
            var ran = false;

            await CreateFilter(context, userId).OnActionExecutionAsync(executing, () =>
            {
                ran = true;
                return Task.FromResult(new ActionExecutedContext(actionContext, [], new object()));
            });

            Assert.That(ran, Is.EqualTo(!rejected));
            Assert.That((executing.Result as ObjectResult)?.StatusCode, Is.EqualTo(rejected ? StatusCodes.Status403Forbidden : null));
        }

        [TestCase(BannedId, "POST", nameof(InvolveNovelModel.OnPostSingleInvolveAsync), true)]
        [TestCase(BannedId, "POST", nameof(InvolveNovelModel.OnPostUnInvolveAsync), false)]
        [TestCase(BannedId, "GET", nameof(InvolveNovelModel.OnGetAsync), false)]
        [TestCase(MemberId, "POST", nameof(InvolveNovelModel.OnPostSingleInvolveAsync), false)]
        public async Task OnPageHandlerExecutionAsync_WithMixedHandlers_AllowsOnlyMarkedHandler(string userId, string method, string handler, bool rejected)
        {
            await using var context = _database.CreateContext();
            var pageContext = new PageContext(new ActionContext(CreateHttpContext(userId, method), new RouteData(), new CompiledPageActionDescriptor()));
            var handlerMethod = new HandlerMethodDescriptor { MethodInfo = typeof(InvolveNovelModel).GetMethod(handler)! };
            var page = new InvolveNovelModel(context, null!, null!, null!, null!, null!, null!);
            var executing = new PageHandlerExecutingContext(pageContext, [], handlerMethod, new Dictionary<string, object?>(), page);
            var ran = false;

            await CreateFilter(context, userId).OnPageHandlerExecutionAsync(executing, () =>
            {
                ran = true;
                return Task.FromResult(new PageHandlerExecutedContext(pageContext, [], handlerMethod, page));
            });

            Assert.That(ran, Is.EqualTo(!rejected));
            Assert.That((executing.Result as ViewResult)?.StatusCode, Is.EqualTo(rejected ? StatusCodes.Status403Forbidden : null));
        }

        [Test]
        public void AllowBannedMember_InWholeSite_MatchesReviewedList()
        {
            var types = typeof(BannedMemberFilter).Assembly.GetTypes()
                .Where(t => typeof(ControllerBase).IsAssignableFrom(t) || typeof(PageModel).IsAssignableFrom(t))
                .ToList();

            var allowedTypes = types
                .Where(t => t.IsDefined(typeof(AllowBannedMemberAttribute), inherit: true))
                .Select(t => $"{t.Namespace!.Split('.')[^1]}.{t.Name}");
            var allowedMethods = types
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(m => m.IsDefined(typeof(AllowBannedMemberAttribute), inherit: true))
                .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

            Assert.That(allowedTypes, Is.EquivalentTo(AllowedTypes));
            Assert.That(allowedMethods, Is.EquivalentTo(AllowedMethods));
        }

        [Test]
        public void AllowBannedMember_OnActions_IsNeverOnReadOnlyMethods()
        {
            // GET 本來就不擋，標了代表標錯地方
            var actions = typeof(BannedMemberFilter).Assembly.GetTypes()
                .Where(t => typeof(ControllerBase).IsAssignableFrom(t))
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(m => m.IsDefined(typeof(AllowBannedMemberAttribute), inherit: true));

            var readOnly = actions
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().All(a => a.HttpMethods.All(HttpMethods.IsGet)))
                .Select(m => m.Name);

            Assert.That(readOnly, Is.Empty);
        }

        /// <summary>
        /// 建立請求
        /// </summary>
        /// <param name="userId">登入的會員；未登入時為 null</param>
        /// <param name="method">HTTP 方法</param>
        /// <returns>HttpContext</returns>
        private static DefaultHttpContext CreateHttpContext(string? userId, string method)
        {
            var identity = userId == null ? new ClaimsIdentity() : new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test");
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
            httpContext.Request.Method = method;
            return httpContext;
        }

        /// <summary>
        /// 建立 filter
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="userId">登入的會員；未登入時為 null</param>
        /// <returns>filter</returns>
        private static BannedMemberFilter CreateFilter(ApplicationDbContext context, string? userId)
        {
            var userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
            return new BannedMemberFilter(context, userManager);
        }
    }
}
