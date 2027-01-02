using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;

using Involver.Authorization.Novel;
using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels;
using Involver.Services;
using Involver.Services.NotificationSetterService;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;


namespace Involver.Pages.Novels;

public class EditModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ITagService tagService,
ICategoryService categoryService,
ISeriesService seriesService,
INovelMemberService memberService,
INotificationSetter notificationSetter) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    [BindProperty]
    public Novel Novel { get; set; }

    /// <summary>
    /// Tagify 送出的標籤（JSON）
    /// </summary>
    [BindProperty]
    [Display(Name = "標籤")]
    [MaxLength(2000)]
    public string TagString { get; set; }

    public string ErrorMessage { get; set; }

    /// <summary>
    /// 送出的系列與前作（Issue #241）
    /// </summary>
    [BindProperty]
    public SeriesFieldsInput SeriesInput { get; set; } = new();

    /// <summary>
    /// 系列與前作欄位的選項；null 時不顯示欄位，也不修改作品的系列與前作
    /// </summary>
    public SeriesFieldsViewModel SeriesFields { get; private set; }

    /// <summary>
    /// 使用者在標籤上的權限等級，決定標籤輸入框能不能直接新增標籤
    /// </summary>
    public TagAuthorLevel TagAuthorLevel { get; set; }

    /// <summary>
    /// 勾選的分類標籤 ID
    /// </summary>
    [BindProperty]
    public List<int> CategoryIds { get; set; } = [];

    /// <summary>
    /// 可選的分類
    /// </summary>
    public IReadOnlyList<CategoryOption> Categories { get; private set; } = [];

    /// <summary>
    /// 分類選擇（小說至少選一個）
    /// </summary>
    public CategoryPickerViewModel CategoryPicker => new()
    {
        Options = Categories,
        SelectedIds = CategoryIds,
        Required = true,
    };

    /// <summary>
    /// 標籤輸入框
    /// </summary>
    public TagInputViewModel TagInput => new()
    {
        Value = TagString,
        Target = TagTarget.Novel,
        Level = TagAuthorLevel,
    };

    /// <summary>
    /// 進階設定（系列與續作、付費限定、可見度與成員）有設定值時預設展開，避免作者以為沒有設定
    /// </summary>
    public bool ShowAdvancedSettings =>
        SeriesInput.SeriesId != null
        || SeriesInput.PrequelId != null
        || Novel?.PrimeRead == true
        || (AccessFields != null && (AccessFields.Visibility != NovelVisibility.Public || AccessFields.CommentPolicy != NovelCommentPolicy.Everyone));

    /// <summary>
    /// 誰能看、誰能發言（Issue #396）；只有作者能改，管理員編輯別人的作品時為 null，不顯示也不修改
    /// </summary>
    public NovelAccessFieldsViewModel AccessFields { get; private set; }

    /// <summary>
    /// 進階設定收合時，沒有設定值的話標題下方列出的項目
    /// </summary>
    public string AdvancedSettingsHint => string.Join(
        "、",
        new[] { SeriesFields != null ? "系列與續作" : null, "付費限定", AccessFields != null ? "可見度與成員" : null }.Where(t => t != null));


    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Novel = await Context.Novels
            .Include(n => n.Profile)
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(m => m.NovelID == id && !m.IsDeleted, cancellationToken);

        if (Novel == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, Novel,
                                              NovelOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 介紹改用 CKEditor 編輯，舊的純文字介紹先轉成 HTML，換行才不會在編輯器裡消失
        Novel.Introduction = Novel.Introduction.PlainTextToHtml();

        // 分類在分類選擇裡顯示，標籤輸入框只放一般標籤
        var tags = Novel.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Novel)).Select(t => new { value = t.Name });
        CategoryIds = Novel.Tags.Where(t => t.IsCategoryFor(CategoryScope.Novel)).Select(t => t.TagId).ToList();
        TagString = JsonSerializer.Serialize(tags);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, UserManager.GetUserId(User), cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);
        SetAccessFields(Novel.ProfileID, Novel);
        SeriesInput = new SeriesFieldsInput { SeriesId = Novel.SeriesId, PrequelId = Novel.PrequelNovelId };
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, Novel.ProfileID, Novel.NovelID, SeriesInput, cancellationToken);

        return Page();
    }



    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        // Fetch data from DB to get OwnerID.
        // 先檢查權限：表單有誤時會重新顯示頁面，裡面有作者的作品與系列
        Novel novelToUpdate = await Context
            .Novels
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(n => n.NovelID == id && !n.IsDeleted, cancellationToken);

        if (novelToUpdate == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, novelToUpdate,
                                              NovelOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        var userId = UserManager.GetUserId(User);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, userId, cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);

        // 系列與前作屬於作品的作者（管理員編輯時也是）；先載入，送出失敗重新顯示時欄位才不會消失
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, novelToUpdate.ProfileID, id, SeriesInput, cancellationToken);
        SetAccessFields(novelToUpdate.ProfileID, Novel);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var tagResult = await tagService.ResolveTagsAsync(
            TagString,
            TagTarget.Novel,
            userId,
            TagAuthorLevel,
            novelToUpdate.Tags.Select(t => t.TagId).ToList(),
            cancellationToken);
        if (!tagResult.Succeeded)
        {
            ErrorMessage = tagResult.ErrorMessage;
            Novel = novelToUpdate; // Re-assign for the view
            return Page();
        }

        var categoryResult = await categoryService.SelectAsync(CategoryIds, tagResult.Tags, TagTarget.Novel, required: true, cancellationToken);
        if (!categoryResult.Succeeded)
        {
            ErrorMessage = categoryResult.ErrorMessage;
            Novel = novelToUpdate; // Re-assign for the view
            return Page();
        }

        var seriesResult = await seriesService.ResolveAsync(RecommendationContentType.Novel, novelToUpdate.ProfileID, id, SeriesInput, cancellationToken);
        if (!seriesResult.Succeeded)
        {
            ErrorMessage = seriesResult.ErrorMessage;
            Novel = novelToUpdate; // Re-assign for the view
            return Page();
        }

        // 一般標籤裡的分類已併入分類
        var updatedTags = tagResult.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Novel)).Concat(categoryResult.Categories).ToList();

        // 只有作者能改可見度；管理員編輯時，表單就算帶了這兩個欄位也不採用
        var previousVisibility = novelToUpdate.Visibility;
        var wasActivePrivate = IsActivePrivate(novelToUpdate);
        Expression<Func<Novel, object>>[] fields = [n => n.Introduction, n => n.PrimeRead, n => n.End, n => n.ImageUrl];
        if (AccessFields != null)
        {
            fields = [.. fields, n => n.Visibility, n => n.CommentPolicy];
        }

        // 上限的檢查會鎖住作者的資料列，和存檔放在同一個交易，連點時不會超過
        await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);

        //Protect from overposting attacks
        if (await TryUpdateModelAsync<Novel>(
            novelToUpdate,
            "Novel",   // Prefix for form value.
            fields))
        {
            if (novelToUpdate.Visibility == NovelVisibility.MembersOnly && novelToUpdate.PrimeRead)
            {
                ErrorMessage = NovelAccessMessages.PrivatePrimeRead;
                return Page();
            }

            // 公開改私人、取消完結都會多一個進行中的私人房間
            if (!wasActivePrivate
                && IsActivePrivate(novelToUpdate)
                && !await memberService.HasPrivateSlotAsync(novelToUpdate.ProfileID, cancellationToken))
            {
                ErrorMessage = NovelAccessMessages.TooManyPrivateNovels;
                return Page();
            }

            //if (memoryStream.Length != 0)
            //{
            //    novelToUpdate.Image = memoryStream.ToArray();
            //}
            novelToUpdate.UpdateTime = DateTime.Now;

            novelToUpdate.Tags = updatedTags;
            novelToUpdate.SeriesId = seriesResult.SeriesId;
            novelToUpdate.Series = seriesResult.NewSeries;
            novelToUpdate.PrequelNovelId = seriesResult.PrequelId;

            try
            {
                await Context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!NovelExists(Novel.NovelID))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            if (previousVisibility == NovelVisibility.MembersOnly && novelToUpdate.Visibility == NovelVisibility.Public)
            {
                // 已經改成公開，通知不因作者離開頁面而中斷
                await notificationSetter.ForNovelOpenedAsync(novelToUpdate.NovelID, CancellationToken.None);
            }

            await tagService.PromotePendingTagsAsync(updatedTags.Select(t => t.TagId), cancellationToken);

            // 標籤、系列、完結是作者的成就：管理員編輯別人的作品時照樣替作者解鎖，
            // 但通知只顯示給作者本人，否則 Toast 會顯示在管理員畫面上
            var toasts = await AchievementService.EvaluateAsync(
                novelToUpdate.ProfileID,
                [AchievementMetric.TagsUsed, AchievementMetric.SeriesCreated, AchievementMetric.NovelsCompleted],
                cancellationToken);

            if (toasts.Count > 0 && novelToUpdate.ProfileID == UserManager.GetUserId(User))
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }

            // 別人在作品列表看不到私人房間，回到作品頁
            return novelToUpdate.Visibility == NovelVisibility.MembersOnly
                ? RedirectToPage("./Details", new { id = novelToUpdate.NovelID })
                : RedirectToPage("./Index");
        }

        return Page();
    }

    /// <summary>
    /// 作者編輯自己的作品時才顯示可見度的設定
    /// </summary>
    /// <param name="authorId">作品的作者</param>
    /// <param name="novel">欄位目前的值</param>
    private void SetAccessFields(string authorId, Novel novel)
    {
        AccessFields = authorId == UserManager.GetUserId(User)
            ? new NovelAccessFieldsViewModel(novel.Visibility, novel.CommentPolicy, novel.NovelID)
            : null;
    }

    /// <summary>
    /// 是不是進行中的私人房間，和 <see cref="INovelMemberService.HasPrivateSlotAsync"/> 計算名額的條件一致
    /// </summary>
    /// <param name="novel">小說</param>
    /// <returns>只有成員能看，而且沒有完結時為 true</returns>
    private static bool IsActivePrivate(Novel novel) => novel.Visibility == NovelVisibility.MembersOnly && !novel.End;

    private bool NovelExists(int id)
    {
        return Context.Novels.Any(e => e.NovelID == id);
    }
}