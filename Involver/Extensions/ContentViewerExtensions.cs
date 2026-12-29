using System.Security.Claims;

using DataAccess.Services;

using Involver.Authorization.Article;
using Involver.Authorization.Novel;

namespace Involver.Extensions;

/// <summary>
/// 把目前的使用者轉成 <see cref="ContentVisibility"/> 判斷用的觀看者
/// </summary>
public static class ContentViewerExtensions
{
    /// <summary>
    /// 依登入狀態與角色建立觀看者
    /// </summary>
    /// <param name="user">目前的使用者</param>
    /// <param name="userId">目前使用者的 ID；未登入時為 null</param>
    /// <returns>觀看者</returns>
    public static ContentViewer ToContentViewer(this ClaimsPrincipal user, string userId)
    {
        if (user == null)
        {
            return new ContentViewer(userId);
        }

        var canEditNovels = user.IsInRole(Novels.NovelAdministratorsRole);
        return new ContentViewer(
            userId,
            CanModerateNovels: canEditNovels || user.IsInRole(Novels.NovelManagersRole),
            CanEditNovels: canEditNovels,
            CanModerateArticles: user.IsInRole(Articles.ArticleAdministratorsRole) || user.IsInRole(Articles.ArticleManagersRole));
    }
}
