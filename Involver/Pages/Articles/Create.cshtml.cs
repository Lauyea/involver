using System.ComponentModel.DataAnnotations;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.Recommendation;

using Involver.Authorization.Article;
using Involver.Common;
using Involver.Extensions;
using Involver.Models.ViewModels;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Articles;

public class CreateModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ITagService tagService,
ICategoryService categoryService,
ISeriesService seriesService,
ILogger<CreateModel> logger) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, UserManager.GetUserId(User), cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Article, cancellationToken);
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Article, UserManager.GetUserId(User), null, SeriesInput, cancellationToken);
        return Page();
    }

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
    /// 系列與前作欄位的選項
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
    /// 進階設定（系列與續作）有設定值時預設展開，避免作者以為沒有設定
    /// </summary>
    public bool ShowAdvancedSettings =>
        SeriesInput.SeriesId != null
        || SeriesInput.PrequelId != null;

    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, userId, cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Article, cancellationToken);
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Article, userId, null, SeriesInput, cancellationToken);

        if (Article.Content?.Length > Parameters.ArticleLength)
        {
            return Page();
        }

        // 作者一律是登入者，不讀表單的值；ProfileID 是必填，綁定時沒有送出的錯誤要先移除
        ModelState.Remove($"{nameof(Article)}.{nameof(Article.ProfileID)}");

        ModelState.AddErrorIfTooComplex("Article.Content", Article.Content);

        if (!ModelState.IsValid)
        {
            return Page();
        }

        Article.ProfileID = userId;

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                                    User, Article,
                                                    ArticleOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        var tagResult = await tagService.ResolveTagsAsync(
            TagString, TagTarget.Article, userId, TagAuthorLevel, cancellationToken: cancellationToken);
        if (!tagResult.Succeeded)
        {
            ErrorMessage = tagResult.ErrorMessage;
            return Page();
        }

        var categoryResult = await categoryService.SelectAsync(CategoryIds, tagResult.Tags, TagTarget.Article, required: false, cancellationToken);
        if (!categoryResult.Succeeded)
        {
            ErrorMessage = categoryResult.ErrorMessage;
            return Page();
        }

        var seriesResult = await seriesService.ResolveAsync(RecommendationContentType.Article, userId, null, SeriesInput, cancellationToken);
        if (!seriesResult.Succeeded)
        {
            ErrorMessage = seriesResult.ErrorMessage;
            return Page();
        }

        // 一般標籤裡的分類已併入分類
        var allTags = tagResult.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Article)).Concat(categoryResult.Categories).ToList();

        Article emptyArticle =
            new()
            {
                Title = "temp",
                Content = "temp content post here.",
                ProfileID = Article.ProfileID
            };

        //Protect from overposting attacks
        if (await TryUpdateModelAsync<Article>(
            emptyArticle,
            "Article",   // Prefix for form value.
            a => a.Title, a => a.Content, a => a.ImageUrl))
        {
            emptyArticle.UpdateTime = DateTime.Now;
            var tempUser = await Context.Profiles.FirstOrDefaultAsync(u => u.ProfileID == Article.ProfileID, cancellationToken);
            emptyArticle.ProfileID = Article.ProfileID;
            emptyArticle.TotalViews = 0;
            emptyArticle.Block = false;
            emptyArticle.TotalCoins = 0;
            emptyArticle.MonthlyCoins = 0;

            emptyArticle.Tags = allTags;
            emptyArticle.SeriesId = seriesResult.SeriesId;
            emptyArticle.Series = seriesResult.NewSeries;
            emptyArticle.PrequelArticleId = seriesResult.PrequelId;

            Context.Articles.Add(emptyArticle);
            await Context.SaveChangesAsync(cancellationToken);

            // 文章已經存檔，標籤與成就失敗只記錄；回報失敗會讓作者重送，多出一篇
            await Context.TryFollowUpAsync(logger, "Article tags", emptyArticle.ArticleID,
                token => tagService.PromotePendingTagsAsync(allTags.Select(t => t.TagId), token), CancellationToken.None);

            List<Toast> toasts = [];
            await Context.TryFollowUpAsync(logger, "Article achievements", emptyArticle.ArticleID, async token => toasts = await AchievementService.EvaluateAsync(
                Article.ProfileID,
                [AchievementMetric.ArticlesPublished, AchievementMetric.TagsUsed, AchievementMetric.SeriesCreated],
                token), CancellationToken.None);

            if (toasts.Count > 0)
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }

            return RedirectToPage("./Index");
        }

        return Page();
    }
}