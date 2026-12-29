using DataAccess.Data;

using Involver.Authorization.Admin;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Navigation;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.UserMenu;

/// <summary>
/// 頁首的頭像選單：個人檔案、我的書房、創作者中心、帳號、主題切換、公告與回報、登出
/// </summary>
public class UserMenuViewComponent(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    IAuthorizationService authorizationService) : ViewComponent
{
    /// <summary>
    /// 會員被封鎖時放進 <see cref="HttpContext.Items"/> 的鍵，_Layout 用它決定要不要顯示封鎖的說明。
    /// 頁首每頁都會查一次會員資料，一起讀出來就不用再查一次
    /// </summary>
    public static readonly object BannedItemKey = new();

    /// <summary>
    /// 輸出登入者的頭像選單；未登入時不輸出任何內容
    /// </summary>
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var userId = userManager.GetUserId(UserClaimsPrincipal);

        if (string.IsNullOrEmpty(userId))
        {
            return Content(string.Empty);
        }

        var cancellationToken = HttpContext.RequestAborted;
        var profile = await context.Profiles
            .Where(p => p.ProfileID == userId)
            .Select(p => new { p.ImageUrl, p.Banned })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (profile?.Banned == true)
        {
            HttpContext.Items[BannedItemKey] = true;
        }

        // 和個人檔案、評論區一樣，沒有設定頭像時用依 ID 產生的預設頭像
        var imageUrl = ImagePlaceholder.AvatarOrDefault(profile?.ImageUrl, userId);

        var canAccessAdmin = (await authorizationService.AuthorizeAsync(UserClaimsPrincipal, AdminPolicies.Access)).Succeeded;

        return View(new UserMenuViewModel(userId, userManager.GetUserName(UserClaimsPrincipal), imageUrl, canAccessAdmin));
    }
}
