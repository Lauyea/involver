using System;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Pages.Creator;
using Involver.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Creator
{
    /// <summary>
    /// 創作者中心的角色募集（/Creator/Recruitment）的測試：匯出只包含採用的角色（條款規定沒有被採用的投稿，作者不得使用）
    /// </summary>
    [TestFixture]
    public class RecruitmentModelTests
    {
        private const string AuthorId = "author";
        private const int NovelId = 7;

        private ICharacterRecruitmentService _service = null!;
        private UserManager<InvolverUser> _userManager = null!;

        [SetUp]
        public void SetUp()
        {
            _service = Substitute.For<ICharacterRecruitmentService>();
            _userManager = Substitute.For<UserManager<InvolverUser>>(
                Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
            _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(AuthorId);
        }

        [TearDown]
        public void TearDown()
        {
            _userManager.Dispose();
        }

        [Test]
        public async Task OnGetExportAdoptedAsync_WithMixedStatuses_ExportsOnlyAdopted()
        {
            UseEditor(
                Submission(1, "採用的角色一", CharacterSubmissionStatus.Adopted),
                Submission(2, "等待回覆的角色", CharacterSubmissionStatus.Pending),
                Submission(3, "沒有採用的角色", CharacterSubmissionStatus.Returned),
                Submission(4, "採用的角色二", CharacterSubmissionStatus.Adopted));

            var result = await CreatePage().OnGetExportAdoptedAsync(CancellationToken.None);

            var file = result as FileContentResult;
            Assert.That(file, Is.Not.Null);
            var text = Encoding.UTF8.GetString(file!.FileContents);
            Assert.That(text, Does.Contain("採用的角色一").And.Contain("採用的角色二"));
            Assert.That(text, Does.Not.Contain("等待回覆的角色").And.Not.Contain("沒有採用的角色"));
            Assert.That(file.FileDownloadName, Does.StartWith("採用的角色"));
        }

        [Test]
        public async Task OnGetExportAdoptedAsync_WithoutAdopted_ReturnsNotFound()
        {
            UseEditor(
                Submission(1, "等待回覆的角色", CharacterSubmissionStatus.Pending),
                Submission(2, "沒有採用的角色", CharacterSubmissionStatus.Returned));

            var result = await CreatePage().OnGetExportAdoptedAsync(CancellationToken.None);

            Assert.That(result, Is.TypeOf<NotFoundResult>());
        }

        [Test]
        public async Task OnGetExportAdoptedAsync_WhenNotOwnNovel_ReturnsNotFound()
        {
            _service.GetEditorAsync(AuthorId, NovelId, Arg.Any<CancellationToken>()).Returns((RecruitmentEditor)null!);

            var result = await CreatePage().OnGetExportAdoptedAsync(CancellationToken.None);

            Assert.That(result, Is.TypeOf<NotFoundResult>());
        }

        /// <summary>
        /// 提示的顏色看訊息的開頭，失敗的訊息要以「錯誤」開頭才會是紅色
        /// </summary>
        [TestCase("review")]
        [TestCase("appearance")]
        [TestCase("remove-appearance")]
        public async Task OnPost_WhenFailed_MarksStatusMessageAsError(string action)
        {
            var failure = new RecruitmentResult("找不到這則投稿。");
            _service.ReviewAsync(default!, default, default, default!, default).ReturnsForAnyArgs(failure);
            _service.AddAppearanceAsync(default!, default, default, default).ReturnsForAnyArgs(failure);
            _service.RemoveAppearanceAsync(default!, default, default).ReturnsForAnyArgs(failure);
            var page = CreatePage();

            _ = action switch
            {
                "review" => await page.OnPostReviewAsync(1, true, string.Empty, CancellationToken.None),
                "appearance" => await page.OnPostAppearanceAsync(1, 2, CancellationToken.None),
                _ => await page.OnPostRemoveAppearanceAsync(1, 1, CancellationToken.None),
            };

            Assert.That(page.StatusMessage, Is.EqualTo("錯誤：找不到這則投稿。"));
        }

        /// <summary>
        /// 讓服務回傳有這些投稿的募集
        /// </summary>
        /// <param name="submissions">投稿</param>
        private void UseEditor(params CharacterSubmissionView[] submissions)
        {
            var editor = new RecruitmentEditor(NovelId, "支線", 3, "中土世界", true, new RecruitmentInput(), CharacterCard.Default, false, submissions, []);
            _service.GetEditorAsync(AuthorId, NovelId, Arg.Any<CancellationToken>()).Returns(editor);
        }

        /// <summary>
        /// 建立一份投稿：只填年齡
        /// </summary>
        /// <param name="id">投稿 ID</param>
        /// <param name="name">角色名稱</param>
        /// <param name="status">狀態</param>
        /// <returns>投稿</returns>
        private static CharacterSubmissionView Submission(int id, string name, CharacterSubmissionStatus status)
            => new(
                id,
                "reader",
                "讀者",
                name,
                [new CharacterFieldValue { Group = "基本資訊", Label = "年齡", Value = "27" }],
                status,
                null,
                DateTime.UtcNow.AddMinutes(id),
                []);

        /// <summary>
        /// 建立作者本人瀏覽的募集頁
        /// </summary>
        /// <returns>頁面</returns>
        private RecruitmentModel CreatePage()
        {
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), new ModelStateDictionary());

            return new RecruitmentModel(_service, _userManager)
            {
                NovelId = NovelId,
                PageContext = new PageContext(actionContext),
            };
        }
    }
}
