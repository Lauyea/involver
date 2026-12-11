using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.Recommendation;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Models.ViewModels;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Articles;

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
    public Article Article { get; set; }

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
    /// 分類選擇（文章可以不選）
    /// </summary>
    public CategoryPickerViewModel CategoryPicker => new()
    {
        Options = Categories,
        SelectedIds = CategoryIds,
        Required = false,
    };

    /// <summary>
    /// 標籤輸入框
    /// </summary>
    public TagInputViewModel TagInput => new()
    {
        Value = TagString,
        Target = TagTarget.Article,
        Level = TagAuthorLevel,
    };

    /// <summary>
    /// 目前的使用者可以封鎖文章（文章管理者、管理員）；只有他們看得到封鎖選項
    /// </summary>
    public bool CanBlock =>
        User.IsInRole(Involver.Authorization.Article.Articles.ArticleManagersRole)
        || User.IsInRole(Involver.Authorization.Article.Articles.ArticleAdministratorsRole);

    /// <summary>
    /// 是否顯示進階設定：有系列欄位或可以封鎖時才有內容
    /// </summary>
    public bool HasAdvancedSettings => SeriesFields != null || CanBlock;

    /// <summary>
    /// 進階設定收合時，沒有設定值的話標題下方列出的項目
    /// </summary>
    public string AdvancedSettingsHint =>
        string.Join("、", new[] { SeriesFields != null ? "系列與續作" : null, CanBlock ? "封鎖" : null }.Where(t => t != null));

    /// <summary>
    /// 進階設定（系列與續作、封鎖）有設定值時預設展開，避免作者以為沒有設定；封鎖只在看得到選項時才算
    /// </summary>
    public bool ShowAdvancedSettings =>
        SeriesInput.SeriesId != null
        || SeriesInput.PrequelId != null
        || (CanBlock && Article?.Block == true);

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        Article = await Context.Articles
            .Include(a => a.Tags)
            .FirstOrDefaultAsync(a => a.ArticleID == id, cancellationToken);

        if (Article == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, Article,
                                              ArticleOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 分類在分類選擇裡顯示，標籤輸入框只放一般標籤
        var tags = Article.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Article)).Select(t => new { value = t.Name });
        CategoryIds = Article.Tags.Where(t => t.IsCategoryFor(CategoryScope.Article)).Select(t => t.TagId).ToList();
        TagString = JsonSerializer.Serialize(tags);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, UserManager.GetUserId(User), cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Article, cancellationToken);

        // 公告與意見回饋不能加入系列，也不能當前作或續作
        if (Article.Type == ArticleType.General)
        {
            SeriesInput = new SeriesFieldsInput { SeriesId = Article.SeriesId, PrequelId = Article.PrequelArticleId };
            SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Article, Article.ProfileID, Article.ArticleID, SeriesInput, cancellationToken);
        }

        return Page();
    }



    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, userId, cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Article, cancellationToken);

        // 系列與前作屬於文章的作者（管理員編輯時也是）；先載入，送出失敗重新顯示時欄位才不會消失
        var ownerId = await Context.Articles
            .Where(a => a.ArticleID == id && a.Type == ArticleType.General)
            .Select(a => a.ProfileID)
            .FirstOrDefaultAsync(cancellationToken);
        if (ownerId != null)
        {
            SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Article, ownerId, id, SeriesInput, cancellationToken);
        }

        if (Article.Content?.Length > Parameters.ArticleLength)
        {
            return Page();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Fetch data from DB to get OwnerID.
        Article articleToUpdate = await Context
            .Articles
            .Include(a => a.Tags)
            .FirstOrDefaultAsync(a => a.ArticleID == id, cancellationToken);

        if (articleToUpdate == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                              User, articleToUpdate,
                                              ArticleOperations.Update);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        var tagResult = await tagService.ResolveTagsAsync(
            TagString,
            TagTarget.Article,
            userId,
            TagAuthorLevel,
            articleToUpdate.Tags.Select(t => t.TagId).ToList(),
            cancellationToken);
        if (!tagResult.Succeeded)
        {
            ErrorMessage = tagResult.ErrorMessage;
            Article = articleToUpdate; // Re-assign for the view
            return Page();
        }

        var categoryResult = await categoryService.SelectAsync(CategoryIds, tagResult.Tags, TagTarget.Article, required: false, cancellationToken);
        if (!categoryResult.Succeeded)
        {
            ErrorMessage = categoryResult.ErrorMessage;
            Article = articleToUpdate; // Re-assign for the view
            return Page();
        }

        SeriesAssignmentResult seriesResult = null;
        if (articleToUpdate.Type == ArticleType.General)
        {
            seriesResult = await seriesService.ResolveAsync(RecommendationContentType.Article, articleToUpdate.ProfileID, id, SeriesInput, cancellationToken);
            if (!seriesResult.Succeeded)
            {
                ErrorMessage = seriesResult.ErrorMessage;
                Article = articleToUpdate; // Re-assign for the view
                return Page();
            }
        }

        // 一般標籤裡的分類已併入分類
        var updatedTags = tagResult.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Article)).Concat(categoryResult.Categories).ToList();

        // 封鎖只有文章管理者、管理員能改；作者送出的 Block 不綁定，表單值可以被竄改
        Expression<Func<Article, object>>[] editableFields = CanBlock
            ? [a => a.Title, a => a.Content, a => a.ImageUrl, a => a.Block]
            : [a => a.Title, a => a.Content, a => a.ImageUrl];

        if (await TryUpdateModelAsync(articleToUpdate, "article", editableFields))
        {
            articleToUpdate.UpdateTime = DateTime.Now;

            articleToUpdate.Tags = updatedTags;
            if (seriesResult != null)
            {
                articleToUpdate.SeriesId = seriesResult.SeriesId;
                articleToUpdate.Series = seriesResult.NewSeries;
                articleToUpdate.PrequelArticleId = seriesResult.PrequelId;
            }

            try
            {
                await Context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!ArticleExists(Article.ArticleID))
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
                articleToUpdate.ProfileID,
                [AchievementMetric.TagsUsed, AchievementMetric.SeriesCreated],
                cancellationToken);

            if (toasts.Count > 0 && articleToUpdate.ProfileID == UserManager.GetUserId(User))
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }

            return RedirectToPage("./Index");
        }

        return Page();
    }

    private bool ArticleExists(int id)
    {
        return Context.Articles.Any(e => e.ArticleID == id);
    }
}