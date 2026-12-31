using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Controllers;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// MessagesApiController 新增與編輯回覆的長度上限
    /// </summary>
    [TestFixture]
    public class MessagesApiControllerTests
    {
        private const string UserId = "reader";
        private const int CommentId = 1;
        private const string OriginalContent = "原本的回覆";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();

            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = UserId, UserName = UserId, Email = "reader@example.test" });
            context.Profiles.Add(new Profile { ProfileID = UserId, UserName = UserId, SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "測試創作", Introduction = "介紹", ProfileID = UserId });
            context.Comments.Add(new Comment { CommentID = CommentId, Content = "<p>評論</p>", NovelID = 1, ProfileID = UserId, UpdateTime = DateTime.Now });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        public void MessageCreateDto_AroundLimit_ReturnsErrorOnlyOverLimit(int extraLength, int expectedErrors)
        {
            var dto = new MessagesApiController.MessageCreateDto { CommentId = CommentId, Content = CreateText(extraLength) };

            Assert.That(GetErrors(dto), Has.Count.EqualTo(expectedErrors));
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        public void MessageUpdateDto_AroundLimit_ReturnsErrorOnlyOverLimit(int extraLength, int expectedErrors)
        {
            var dto = new MessagesApiController.MessageUpdateDto { Content = CreateText(extraLength) };

            Assert.That(GetErrors(dto), Has.Count.EqualTo(expectedErrors));
        }

        [Test]
        public void MessageCreateDto_OverLimit_ExplainsLimit()
        {
            var errors = GetErrors(new MessagesApiController.MessageCreateDto { Content = CreateText(1) });

            Assert.That(errors[0].ErrorMessage, Does.StartWith($"留言最多 {Parameters.MessageLength} 個字"));
        }

        [Test]
        public async Task CreateMessage_AtLimit_SavesWholeContent()
        {
            await using var context = _database.CreateContext();
            var content = CreateText(0);

            var result = await CreateController(context).CreateMessageAsync(new() { CommentId = CommentId, Content = content });

            Assert.That(result.Result, Is.InstanceOf<CreatedAtRouteResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync()).Content, Is.EqualTo(content));
        }

        [Test]
        public async Task CreateMessage_WhenSanitizedContentOverLimit_ReturnsBadRequestAndSavesNothing()
        {
            // & 跳脫後變成 &amp;，送出時在上限內，消毒後超過
            await using var context = _database.CreateContext();

            var result = await CreateController(context).CreateMessageAsync(new() { CommentId = CommentId, Content = new string('&', Parameters.MessageLength) });

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That(await check.Messages.AnyAsync(), Is.False);
        }

        [Test]
        public async Task UpdateMessage_AtLimit_SavesWholeContent()
        {
            var messageId = await AddMessageAsync();
            await using var context = _database.CreateContext();
            var content = CreateText(0);

            await CreateController(context).UpdateMessageAsync(messageId, new() { Content = content });

            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync()).Content, Is.EqualTo(content));
        }

        [Test]
        public async Task UpdateMessage_WhenSanitizedContentOverLimit_ReturnsBadRequestAndKeepsContent()
        {
            var messageId = await AddMessageAsync();
            await using var context = _database.CreateContext();

            var result = await CreateController(context).UpdateMessageAsync(messageId, new() { Content = new string('&', Parameters.MessageLength) });

            Assert.That(result.Result, Is.InstanceOf<BadRequestObjectResult>());
            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync()).Content, Is.EqualTo(OriginalContent));
        }

        [TestCase(nameof(MessagesApiController.CreateMessageAsync))]
        [TestCase(nameof(MessagesApiController.UpdateMessageAsync))]
        public void RequestSizeLimit_OnContentActions_AllowsContentAtLimit(string actionName)
        {
            var limit = typeof(MessagesApiController).GetMethod(actionName)!.GetCustomAttribute<RequestSizeLimitAttribute>() as IRequestSizeLimitMetadata;

            // 中文的 UTF-8 是 3 個位元組
            Assert.That(limit?.MaxRequestBodySize, Is.GreaterThan(Parameters.MessageLength * 3));
        }

        /// <summary>
        /// 產生比上限多幾個字的純文字
        /// </summary>
        /// <param name="extraLength">比上限多的字數</param>
        /// <returns>純文字</returns>
        private static string CreateText(int extraLength) => new('字', Parameters.MessageLength + extraLength);

        /// <summary>
        /// 依驗證屬性檢查請求內容
        /// </summary>
        /// <param name="dto">請求內容</param>
        /// <returns>驗證錯誤；通過時是空的</returns>
        private static List<ValidationResult> GetErrors(object dto)
        {
            var errors = new List<ValidationResult>();
            Validator.TryValidateObject(dto, new ValidationContext(dto), errors, validateAllProperties: true);
            return errors;
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public async Task MessageEndpoints_ByContentState_WorkOnlyWhenPublic(bool isNovelDeleted, bool isCommentBlocked, bool works)
        {
            var messageId = await AddMessageAsync();
            await using (var setup = _database.CreateContext())
            {
                await setup.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.IsDeleted, isNovelDeleted));
                await setup.Comments.ExecuteUpdateAsync(s => s.SetProperty(c => c.Block, isCommentBlocked));
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var create = await controller.CreateMessageAsync(new() { CommentId = CommentId, Content = "新的回覆" });
            var agree = await controller.AgreeAsync(messageId, CancellationToken.None);
            var update = await controller.UpdateMessageAsync(messageId, new() { Content = "改過的回覆" });

            Assert.Multiple(() =>
            {
                Assert.That(create.Result, Is.InstanceOf(works ? typeof(CreatedAtRouteResult) : typeof(NotFoundObjectResult)));
                Assert.That(agree, Is.InstanceOf(works ? typeof(OkObjectResult) : typeof(NotFoundResult)));
                // 成功時直接回傳內容，沒有 Result；評論被封鎖或作品不公開時 404
                Assert.That(update.Result is NotFoundResult, Is.EqualTo(!works));
            });
            await using var check = _database.CreateContext();
            Assert.That(await check.Messages.CountAsync(), Is.EqualTo(works ? 2 : 1));
        }

        [Test]
        public async Task MessageEndpoints_WhenOnlyMembersCanComment_NonMembersCanOnlyAgree()
        {
            var messageId = await AddMessageAsync();
            await using (var setup = _database.CreateContext())
            {
                // 作品改到別人名下，登入的人就不是作者，也不是成員
                setup.Users.Add(new InvolverUser { Id = "owner", UserName = "owner" });
                setup.Profiles.Add(new Profile { ProfileID = "owner", UserName = "owner", SeqNo = 99 });
                await setup.SaveChangesAsync();
                await setup.Novels.ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.CommentPolicy, NovelCommentPolicy.MembersOnly)
                    .SetProperty(n => n.ProfileID, "owner"));
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var create = await controller.CreateMessageAsync(new() { CommentId = CommentId, Content = "新的回覆" });
            var agree = await controller.AgreeAsync(messageId, CancellationToken.None);
            var update = await controller.UpdateMessageAsync(messageId, new() { Content = "改過的回覆" });

            Assert.Multiple(() =>
            {
                Assert.That(create.Result, Is.InstanceOf<NotFoundObjectResult>());
                Assert.That(agree, Is.InstanceOf<OkObjectResult>());
                Assert.That(update.Result, Is.InstanceOf<NotFoundResult>());
            });
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task GetMessages_ByAnonymousAndNovelState_ReturnsOnlyWhenPublic(bool isNovelDeleted, bool found)
        {
            await AddMessageAsync();
            await using (var setup = _database.CreateContext())
            {
                await setup.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.IsDeleted, isNovelDeleted));
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context);
            controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

            var result = await controller.GetMessagesAsync(CommentId, CancellationToken.None);

            Assert.That(result.Result is NotFoundResult, Is.EqualTo(!found));
        }

        [Test]
        public async Task BlockedMessage_ByItsAuthor_CannotBeEditedOrDeleted()
        {
            var messageId = await AddMessageAsync();
            await using (var setup = _database.CreateContext())
            {
                await setup.Messages.ExecuteUpdateAsync(s => s.SetProperty(m => m.Block, true));
            }

            await using var context = _database.CreateContext();
            var controller = CreateController(context);

            var update = await controller.UpdateMessageAsync(messageId, new() { Content = "改過的回覆" });
            var delete = await controller.DeleteMessageAsync(messageId);

            Assert.That(update.Result, Is.InstanceOf<ForbidResult>());
            Assert.That((delete as ObjectResult)?.StatusCode, Is.EqualTo(403));
            await using var check = _database.CreateContext();
            Assert.That((await check.Messages.SingleAsync()).Content, Is.EqualTo(OriginalContent));
        }

        /// <summary>
        /// 新增一則回覆
        /// </summary>
        /// <returns>回覆 ID</returns>
        private async Task<int> AddMessageAsync()
        {
            await using var setup = _database.CreateContext();
            var message = new Message { CommentID = CommentId, ProfileID = UserId, Content = OriginalContent, UpdateTime = DateTime.Now };
            setup.Messages.Add(message);
            await setup.SaveChangesAsync();
            return message.MessageID;
        }

        /// <summary>
        /// 建立已登入、所有權限檢查都通過的 controller
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <returns>controller</returns>
        private static MessagesApiController CreateController(ApplicationDbContext context)
        {
            var userManager = new UserManager<InvolverUser>(
                new UserStore<InvolverUser>(context),
                Options.Create(new IdentityOptions()),
                new PasswordHasher<InvolverUser>(),
                [],
                [],
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                NullLogger<UserManager<InvolverUser>>.Instance);

            var authorizationService = Substitute.For<IAuthorizationService>();
            authorizationService
                .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
                .Returns(AuthorizationResult.Success());

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "Test");

            return new MessagesApiController(
                context,
                authorizationService,
                userManager,
                Substitute.For<INotificationSetter>(),
                Substitute.For<IAchievementService>(),
                Substitute.For<IMissionService>(),
                Substitute.For<ICoreReaderService>(),
                new AnkaService(context, TimeProvider.System))
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
                }
            };
        }
    }
}
