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
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Novels;

public class CreateModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ITagService tagService,
ICategoryService categoryService,
ISeriesService seriesService,
INovelMemberService memberService,
ILogger<CreateModel> logger) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    /// <summary>
    /// 名稱去掉前後空白後的最少字數，和 <see cref="Novel.Title"/> 的 StringLength 一致
    /// </summary>
    private const int MinTitleLength = 2;

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, UserManager.GetUserId(User), cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, UserManager.GetUserId(User), null, SeriesInput, cancellationToken);
        return Page();
    }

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
        || AccessFields.Visibility != NovelVisibility.Public
        || AccessFields.CommentPolicy != NovelCommentPolicy.Everyone;

    /// <summary>
    /// 誰能看、誰能發言（Issue #396）
    /// </summary>
    public NovelAccessFieldsViewModel AccessFields => new(Novel?.Visibility ?? NovelVisibility.Public, Novel?.CommentPolicy ?? NovelCommentPolicy.Everyone);

    // Use for upload file
    //[BindProperty]
    //public BufferedSingleFileUploadDb FileUpload { get; set; }


    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        TagAuthorLevel = await tagService.GetAuthorLevelAsync(User, userId, cancellationToken);
        Categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);
        SeriesFields = await seriesService.GetFieldsAsync(RecommendationContentType.Novel, userId, null, SeriesInput, cancellationToken);

        // 作者一律是登入者，不讀表單的值（Issue #292）；ProfileID 是必填，綁定時沒有送出的錯誤要先移除
        ModelState.Remove($"{nameof(Novel)}.{nameof(Novel.ProfileID)}");

        if (!ModelState.IsValid)
        {
            return Page();
        }

        Novel.ProfileID = userId;

        var isAuthorized = await AuthorizationService.AuthorizeAsync(
                                                    User, Novel,
                                                    NovelOperations.Create);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }

        // 名稱存檔時會去掉前後空白，長度要用去掉後的算，否則「 a 」這種名稱會通過驗證
        if (Novel.Title.Trim().Length < MinTitleLength)
        {
            ModelState.AddModelError(
                $"{nameof(Novel)}.{nameof(Novel.Title)}",
                $"標題至少要有 {MinTitleLength} 個字元（不算前後空白）。");
            return Page();
        }

        if (Novel.Visibility == NovelVisibility.MembersOnly && Novel.PrimeRead)
        {
            ErrorMessage = NovelAccessMessages.PrivatePrimeRead;
            return Page();
        }

        var duplicate = await FindDuplicateTitleAsync(Novel.Title, userId, cancellationToken);
        if (duplicate != null)
        {
            var reason = duplicate.VisibleTitle != null
                ? $"已經有同名的小說「{duplicate.VisibleTitle}」"
                : "這個名稱已經有人使用";
            ModelState.AddModelError(
                $"{nameof(Novel)}.{nameof(Novel.Title)}",
                $"{reason}，請換一個名稱。開頭的 [同人二創] 這類標籤、空白、標點與大小寫不算名稱的差別。");
            return Page();
        }

        var tagResult = await tagService.ResolveTagsAsync(
            TagString, TagTarget.Novel, userId, TagAuthorLevel, cancellationToken: cancellationToken);
        if (!tagResult.Succeeded)
        {
            ErrorMessage = tagResult.ErrorMessage;
            return Page();
        }

        var categoryResult = await categoryService.SelectAsync(CategoryIds, tagResult.Tags, TagTarget.Novel, required: true, cancellationToken);
        if (!categoryResult.Succeeded)
        {
            ErrorMessage = categoryResult.ErrorMessage;
            return Page();
        }

        var seriesResult = await seriesService.ResolveAsync(RecommendationContentType.Novel, userId, null, SeriesInput, cancellationToken);
        if (!seriesResult.Succeeded)
        {
            ErrorMessage = seriesResult.ErrorMessage;
            return Page();
        }

        // 一般標籤裡的分類已併入分類
        var allTags = tagResult.Tags.Where(t => !t.IsCategoryFor(CategoryScope.Novel)).Concat(categoryResult.Categories).ToList();

        Novel emptyNovel =
            new()
            {
                Title = "temp title",
                Introduction = "temp introduction",
                ProfileID = userId
            };

        // Code below use for upload file
        //using (var memoryStream = new MemoryStream())
        //{
        //    if (FileUpload.FormFile != null)
        //    {
        //        await FileUpload.FormFile.CopyToAsync(memoryStream);
        //    }

        //    // Upload the file if less than 260 KB
        //    if (memoryStream.Length < 262144)
        //    {

        //    }
        //    else
        //    {
        //        ModelState.AddModelError("FileUpload", "這個檔案太大了");
        //    }
        //}

        //Protect from overposting attacks
        if (await TryUpdateModelAsync<Novel>(
            emptyNovel,
            "Novel",   // Prefix for form value.
            n => n.Title, n => n.Introduction, n => n.PrimeRead, n => n.Visibility, n => n.CommentPolicy, n => n.ImageUrl))
        {
            //if (memoryStream.Length != 0)
            //{
            //    emptyNovel.Image = memoryStream.ToArray();
            //}
            emptyNovel.Title = emptyNovel.Title.Trim();
            emptyNovel.UpdateTime = DateTime.Now;
            emptyNovel.CreateTime = DateTime.Now;

            emptyNovel.Tags = allTags;
            emptyNovel.SeriesId = seriesResult.SeriesId;
            emptyNovel.Series = seriesResult.NewSeries;
            emptyNovel.PrequelNovelId = seriesResult.PrequelId;

            // 上限的檢查會鎖住作者的資料列，和存檔放在同一個交易，連點時不會超過
            await using (var transaction = await Context.Database.BeginTransactionAsync(cancellationToken))
            {
                if (emptyNovel.Visibility == NovelVisibility.MembersOnly && !await memberService.HasPrivateSlotAsync(userId, cancellationToken))
                {
                    ErrorMessage = NovelAccessMessages.TooManyPrivateNovels;
                    return Page();
                }

                Context.Novels.Add(emptyNovel);
                await Context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            // 小說已經存檔，標籤與成就失敗只記錄；回報失敗會讓作者重送，多出一部
            await Context.TryFollowUpAsync(logger, "Novel tags", emptyNovel.NovelID,
                token => tagService.PromotePendingTagsAsync(allTags.Select(t => t.TagId), token), CancellationToken.None);

            List<Toast> toasts = [];
            await Context.TryFollowUpAsync(logger, "Novel achievements", emptyNovel.NovelID, async token => toasts = await AchievementService.EvaluateAsync(
                userId,
                [AchievementMetric.NovelsPublished, AchievementMetric.TagsUsed, AchievementMetric.SeriesCreated, AchievementMetric.NovelsCompleted],
                token), CancellationToken.None);

            if (toasts.Count > 0)
            {
                TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }

            // 私人房間不在作品列表裡，直接到作品頁打開成員名單，讓作者邀請成員
            return emptyNovel.Visibility == NovelVisibility.MembersOnly
                ? RedirectToPage("./Details", pageHandler: null, routeValues: new { id = emptyNovel.NovelID }, fragment: "members")
                : RedirectToPage("./Index");
        }

        return Page();
    }

    /// <summary>
    /// 找出全站和新名稱同名的小說（比對規則見 <see cref="NovelTitleNormalizer"/>）；已刪除的小說不算
    /// </summary>
    /// <param name="title">新的小說名稱</param>
    /// <param name="userId">目前使用者的 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>同名的結果；沒有同名時回傳 null</returns>
    private async Task<DuplicateTitle> FindDuplicateTitleAsync(string title, string userId, CancellationToken cancellationToken)
    {
        // 和小說頁（/Novels/Details）的條件一致：不公開的小說只有作者與小說的管理者看得到
        var canViewAll = User.IsInRole(Authorization.Novel.Novels.NovelManagersRole)
            || User.IsInRole(Authorization.Novel.Novels.NovelAdministratorsRole);

        // 名稱要先去掉標籤、空白與標點才能比對，SQL 做不到，所以撈出名稱在記憶體比對；只在建立小說時執行一次
        var existingNovels = await Context.Novels
            .Where(n => !n.IsDeleted)
            .Select(n => new { n.Title, IsVisible = canViewAll || n.ProfileID == userId || (!n.Block && (n.Visibility == NovelVisibility.Public || n.Members!.Any(m => m.ProfileId == userId))) })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 先找看得到的，訊息才能告訴作者是哪一部
        var visibleTitle = NovelTitleNormalizer.FindDuplicate(title, existingNovels.Where(n => n.IsVisible).Select(n => n.Title));
        if (visibleTitle != null)
        {
            return new DuplicateTitle(visibleTitle);
        }

        var hiddenTitle = NovelTitleNormalizer.FindDuplicate(title, existingNovels.Where(n => !n.IsVisible).Select(n => n.Title));
        return hiddenTitle != null ? new DuplicateTitle(null) : null;
    }

    /// <summary>
    /// 有同名小說時的結果
    /// </summary>
    /// <param name="VisibleTitle">使用者看得到的同名小說名稱；同名的小說都看不到時為 null</param>
    private sealed record DuplicateTitle(string VisibleTitle);
}