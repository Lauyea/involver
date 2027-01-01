using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Pages.Novels;
using Involver.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages.Novels;

/// <summary>
/// 角色募集頁（/Novels/Recruitment）送出失敗時保留內容的測試
/// </summary>
[TestFixture]
public class RecruitmentModelTests
{
    private const string ReaderId = "reader";
    private const int NovelId = 7;

    private static readonly CharacterField Age = new() { Group = "基本資訊", Label = "年齡" };
    private static readonly CharacterField Past = new() { Group = "背景", Label = "過去", Long = true };
    private static readonly CharacterField Weapon = new() { Group = "基本資訊", Label = "武器" };

    private UserManager<InvolverUser> _userManager = null!;

    [SetUp]
    public void SetUp()
    {
        _userManager = Substitute.For<UserManager<InvolverUser>>(
            Substitute.For<IUserStore<InvolverUser>>(), null, null, null, null, null, null, null, null);
        _userManager.GetUserId(Arg.Any<ClaimsPrincipal>()).Returns(ReaderId);
    }

    [TearDown]
    public void TearDown()
    {
        _userManager.Dispose();
    }

    /// <summary>
    /// 填寫期間作者插入了新欄位：內容要跟著欄位名稱走，不能照原本的位置填到別的欄位
    /// </summary>
    [Test]
    public async Task OnPostAsync_WhenLayoutChanged_RefillsByFieldName()
    {
        var page = await PostAsync(submittedVersion: 1, RecruitmentModel.ToLayout([Age, Past]), currentVersion: 2, [Weapon, Age, Past]);

        Assert.That(page.IsLayoutChanged, Is.True);
        Assert.That(FieldValues(page), Is.EqualTo(new[] { null, "二十歲", "在山裡長大" }));
    }

    [Test]
    public async Task OnPostAsync_WhenFieldWasRemoved_DropsOnlyThatValue()
    {
        var page = await PostAsync(submittedVersion: 1, RecruitmentModel.ToLayout([Age, Past]), currentVersion: 2, [Past]);

        Assert.That(FieldValues(page), Is.EqualTo(new[] { "在山裡長大" }));
    }

    [TestCase(null)]
    [TestCase("不是 JSON")]
    [TestCase("null")]
    public async Task OnPostAsync_WhenLayoutChangedWithoutValidLayout_LeavesFieldsEmpty(string? layout)
    {
        var page = await PostAsync(submittedVersion: 1, layout, currentVersion: 2, [Weapon, Age]);

        Assert.That(FieldValues(page), Is.EqualTo(new string?[] { null, null }));
    }

    [Test]
    public async Task OnPostAsync_WhenLayoutIsSame_KeepsValuesInPlace()
    {
        var page = await PostAsync(submittedVersion: 1, layout: null, currentVersion: 1, [Age, Past]);

        Assert.That(page.IsLayoutChanged, Is.False);
        Assert.That(FieldValues(page), Is.EqualTo(new[] { "二十歲", "在山裡長大" }));
    }

    /// <summary>
    /// 送出「二十歲、在山裡長大」，服務回報失敗
    /// </summary>
    /// <param name="submittedVersion">投稿人看到的版本</param>
    /// <param name="layout">投稿人看到的欄位順序</param>
    /// <param name="currentVersion">目前的版本</param>
    /// <param name="fields">目前的欄位</param>
    /// <returns>重新顯示的頁面</returns>
    private async Task<RecruitmentModel> PostAsync(long submittedVersion, string? layout, long currentVersion, IReadOnlyList<CharacterField> fields)
    {
        var service = Substitute.For<ICharacterRecruitmentService>();
        service.SubmitAsync(default, default!, default, default!, default!, default).ReturnsForAnyArgs(new RecruitmentResult("請確認內容後再送出一次。"));
        service.GetPublicAsync(NovelId, ReaderId, Arg.Any<CancellationToken>()).Returns(
            new RecruitmentPublicView(NovelId, "支線", 1, "系列", "author", "需要的角色", null!, true, currentVersion, fields, false, true, 0, []));
        var page = new RecruitmentModel(service, _userManager)
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() },
            Id = NovelId,
            CharacterName = "嚮導",
            FieldsVersion = submittedVersion,
            FieldLayout = layout!,
            Values = ["二十歲", "在山裡長大"],
        };

        var result = await page.OnPostAsync(CancellationToken.None);

        Assert.That(result, Is.InstanceOf<PageResult>());
        return page;
    }

    /// <summary>
    /// 每個欄位重新顯示的內容，順序和目前的欄位相同
    /// </summary>
    /// <param name="page">頁面</param>
    /// <returns>內容</returns>
    private static IEnumerable<string?> FieldValues(RecruitmentModel page) =>
        page.View.Fields.Select((field, index) => page.FieldInput(new CharacterCardFormField(index, field)).Value);
}