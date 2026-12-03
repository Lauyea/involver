using DataAccess.Data;
using DataAccess.Models.Recommendation;

using Involver.Services.ContentLists;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Views.Shared.Components.ContentListActions;

/// <summary>
/// 作品頁的「喜歡」與「加入清單」按鈕（Issue #286）。喜歡數不公開，只有作者在創作者中心看得到
/// </summary>
/// <param name="contentListService">清單服務</param>
/// <param name="userManager">帳號管理</param>
public class ContentListActionsViewComponent(
    IContentListService contentListService,
    UserManager<InvolverUser> userManager) : ViewComponent
{
    /// <summary>
    /// 產生「喜歡」與「加入清單」按鈕
    /// </summary>
    /// <param name="contentType">作品類型</param>
    /// <param name="contentId">作品 ID</param>
    /// <param name="title">作品標題（「加入清單」對話框的標題用）</param>
    /// <returns>View</returns>
    public async Task<IViewComponentResult> InvokeAsync(RecommendationContentType contentType, int contentId, string title)
    {
        var userId = userManager.GetUserId(UserClaimsPrincipal);
        var isLiked = await contentListService.IsLikedAsync(userId, contentType, contentId, HttpContext.RequestAborted);
        var returnUrl = $"{Request.PathBase}{Request.Path}{Request.QueryString}";

        return View(new ContentListActionsViewModel
        {
            ContentType = contentType,
            ContentId = contentId,
            Title = title,
            IsSignedIn = userId != null,
            IsLiked = isLiked,
            LoginUrl = Url.Page("/Account/Login", new { area = "Identity", returnUrl }),
            LikeUrl = $"/api/v1/{(contentType == RecommendationContentType.Novel ? "novels" : "articles")}/{contentId}/like",
        });
    }
}

/// <summary>
/// 「喜歡」與「加入清單」按鈕的資料
/// </summary>
public class ContentListActionsViewModel
{
    /// <summary>
    /// 作品類型
    /// </summary>
    public RecommendationContentType ContentType { get; init; }

    /// <summary>
    /// 作品 ID
    /// </summary>
    public int ContentId { get; init; }

    /// <summary>
    /// 作品標題
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 是否登入；未登入時按鈕導向登入頁
    /// </summary>
    public bool IsSignedIn { get; init; }

    /// <summary>
    /// 目前使用者是否已經喜歡
    /// </summary>
    public bool IsLiked { get; init; }

    /// <summary>
    /// 登入頁網址（登入後回到這一頁）
    /// </summary>
    public string LoginUrl { get; init; }

    /// <summary>
    /// 喜歡的 API 網址
    /// </summary>
    public string LikeUrl { get; init; }
}
