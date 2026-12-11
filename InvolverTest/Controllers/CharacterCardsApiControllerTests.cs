using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Controllers;
using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// CharacterCardsApiController 的測試：只有系列作者能解析與產生角色卡格式，只有核心讀者能匯入角色卡
    /// </summary>
    [TestFixture]
    public class CharacterCardsApiControllerTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const int SeriesId = 7;
        private const int NovelId = 3;

        private SqliteTestDatabase _database = null!;
        private ICharacterRecruitmentService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            _service = Substitute.For<ICharacterRecruitmentService>();
            _service.GetCardEditorAsync(AuthorId, SeriesId, Arg.Any<CancellationToken>())
                .Returns(new CharacterCardEditor(SeriesId, "中土世界", false, CharacterCard.Default, 0));
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task CreateFormatImportAsync_WhenNotOwner_ReturnsNotFound()
        {
            using var context = _database.CreateContext();

            var result = await CreateController(context, ReaderId).CreateFormatImportAsync(SeriesId, new() { Text = "- **年齡**：（提示）" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
        }

        [Test]
        public async Task CreateFormatImportAsync_WhenOwner_ReturnsFields()
        {
            using var context = _database.CreateContext();

            var result = await CreateController(context, AuthorId).CreateFormatImportAsync(SeriesId, new() { Text = "__基本資訊__\n- **年齡** ★：（當下角色年齡）" }, CancellationToken.None);

            var fields = (IReadOnlyList<CharacterField>)GetProperty(result, "Fields")!;
            Assert.That(fields, Has.Count.EqualTo(1));
            Assert.That(fields[0].Featured, Is.True);
        }

        [Test]
        public async Task CreateFormatExportAsync_WithJsonFormat_ReturnsJsonFileName()
        {
            using var context = _database.CreateContext();
            var request = new CharacterCardsApiController.CardFieldsRequest
            {
                Format = "json",
                Fields = [new CharacterFieldInput { Group = "基本資訊", Label = "年齡", Hint = "年齡" }],
            };

            var result = await CreateController(context, AuthorId).CreateFormatExportAsync(SeriesId, request, CancellationToken.None);

            Assert.That((string)GetProperty(result, "fileName")!, Does.EndWith(".json"));
            Assert.That((string)GetProperty(result, "text")!, Does.Contain("\"label\": \"年齡\""));
        }

        [Test]
        public async Task CreateCardImportAsync_WhenNotCoreReader_ReturnsForbidden()
        {
            using var context = _database.CreateContext();
            _service.GetPublicAsync(NovelId, ReaderId, Arg.Any<CancellationToken>()).Returns(PublicView(isCoreReader: false));

            var result = await CreateController(context, ReaderId).CreateCardImportAsync(NovelId, new() { Text = "- **年齡**：27" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<StatusCodeResult>());
            Assert.That(((StatusCodeResult)result).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        }

        [Test]
        public async Task CreateCardImportAsync_WhenSignedOut_ReturnsUnauthorized()
        {
            using var context = _database.CreateContext();

            var result = await CreateController(context, null).CreateCardImportAsync(NovelId, new() { Text = "- **年齡**：27" }, CancellationToken.None);

            Assert.That(result, Is.InstanceOf<UnauthorizedResult>());
        }

        [Test]
        public async Task CreateCardImportAsync_WhenCoreReader_ReturnsValues()
        {
            using var context = _database.CreateContext();
            _service.GetPublicAsync(NovelId, ReaderId, Arg.Any<CancellationToken>()).Returns(PublicView(isCoreReader: true));

            var result = await CreateController(context, ReaderId).CreateCardImportAsync(NovelId, new() { Text = "## 艾菈\n__基本資訊__\n- **年齡**：27" }, CancellationToken.None);

            Assert.That(GetProperty(result, "CharacterName"), Is.EqualTo("艾菈"));
            Assert.That(((IReadOnlyList<string>)GetProperty(result, "Values")!)[1], Is.EqualTo("27"));
        }

        /// <summary>
        /// 讀者看到的募集頁，角色卡是預設範本
        /// </summary>
        private static RecruitmentPublicView PublicView(bool isCoreReader)
            => new(NovelId, "支線", SeriesId, "中土世界", AuthorId, "嚮導", null, true, 0, CharacterCard.Default, false, isCoreReader, 0, []);

        /// <summary>
        /// 取出 200 回應裡的屬性
        /// </summary>
        private static object? GetProperty(IActionResult result, string name)
        {
            var ok = result as OkObjectResult;
            Assert.That(ok, Is.Not.Null, "應回傳 200");
            return ok!.Value!.GetType().GetProperty(name)!.GetValue(ok.Value);
        }

        /// <summary>
        /// 建立以指定使用者登入的 controller；userId 為 null 時是未登入
        /// </summary>
        private CharacterCardsApiController CreateController(ApplicationDbContext context, string? userId)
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
            var identity = userId == null
                ? new ClaimsIdentity()
                : new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "Test");

            return new CharacterCardsApiController(_service, userManager)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
                },
            };
        }
    }
}
