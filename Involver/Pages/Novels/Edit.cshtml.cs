using System.ComponentModel.DataAnnotations;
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
ISeriesService seriesService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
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
    /// 進階設定（系列與續作、付費限定）有設定值時預設展開，避免作者以為沒有設定
    /// </summary>
    public bool ShowAdvancedSettings =>
        SeriesInput.SeriesId != null
        || SeriesInput.PrequelId != null
        || Novel?.PrimeRead == true;

    /// <summary>
    /// 進階設定收合時，沒有設定值的話標題下方列出的項目
    /// </summary>
    public string AdvancedSettingsHint => SeriesFields != null ? "系列與續作、付費限定" : "付費限定";


    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Novel = await Context.Novels
            .Include(n => n.Profile)
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(m => m.NovelID == id, cancellationToken);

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
        SeriesInput = new SeriesFieldsInput { SeriesId = Novel.SeriesId, PrequelId = Novel.PrequelNovelId };
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, Novel.ProfileID, Novel.NovelID, SeriesInput, cancellationToken);

        return Page();
    }



    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, userId, cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);

        // 系列與前作屬於作品的作者（管理員編輯時也是）；先載入，送出失敗重新顯示時欄位才不會消失
        var ownerId = await Context.Novels
            .Where(n => n.NovelID == id)
            .Select(n => n.ProfileID)
            .FirstOrDefaultAsync(cancellationToken);
        if (ownerId != null)
        {
            SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, ownerId, id, SeriesInput, cancellationToken);
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Fetch data from DB to get OwnerID.
        Novel novelToUpdate = await Context
            .Novels
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(n => n.NovelID == id, cancellationToken);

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

        //Protect from overposting attacks
        if (await TryUpdateModelAsync<Novel>(
            novelToUpdate,
            "Novel",   // Prefix for form value.
            n => n.Introduction, n => n.PrimeRead, n => n.End, n => n.ImageUrl))
        {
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

            return RedirectToPage("./Index");
        }

        return Page();
    }

    private bool NovelExists(int id)
    {
        return Context.Novels.Any(e => e.NovelID == id);
    }
}