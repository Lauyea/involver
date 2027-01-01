#nullable enable

using System.Security.Cryptography;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <inheritdoc />
public class UserAccountService(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager) : IUserAccountService
{
    /// <summary>
    /// 匿名化後的用戶名前綴；只用 Identity 允許的字元，兩邊用同一個名字
    /// </summary>
    public const string DeletedUserNamePrefix = "deleted-";

    /// <summary>
    /// 用戶名使用保留的開頭時的說明
    /// </summary>
    public const string ReservedUserNameMessage = $"「{DeletedUserNamePrefix}」開頭的用戶名由系統保留，請換一個";

    /// <summary>
    /// 用戶名超過長度上限時的說明
    /// </summary>
    public static readonly string UserNameTooLongMessage = $"用戶名最多 {Parameters.UserNameLength} 個字元";

    /// <summary>
    /// Email 的 @ 前面沒有可以使用的字元時，用戶名的開頭
    /// </summary>
    private const string FallbackUserName = "user";

    /// <summary>
    /// 用戶名撞名時，後面加上的數字最少幾位
    /// </summary>
    private const int MinSuffixDigits = 4;

    /// <summary>
    /// 用戶名撞名時，後面加上的數字最多幾位
    /// </summary>
    private const int MaxSuffixDigits = 9;

    /// <summary>
    /// 匿名化後的 Email 網域（RFC 2606 保留網域，不會寄得出去）
    /// </summary>
    public const string DeletedEmailDomain = "deleted.invalid";

    /// <summary>
    /// 是否為保留給已刪除帳號的用戶名（不分大小寫）
    /// </summary>
    /// <param name="userName">會員想使用的用戶名</param>
    /// <returns>保留的用戶名為 true</returns>
    public static bool IsReservedUserName(string? userName) =>
        userName?.StartsWith(DeletedUserNamePrefix, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// 檢查新的用戶名能不能使用（保留的開頭、長度）。註冊、外部登入建立帳號與改用戶名都要檢查。
    /// Identity 的用戶名可以到 <see cref="Parameters.AccountLookupMaxLength"/> 字，但 Profile 只能存 <see cref="Parameters.UserNameLength"/> 字
    /// </summary>
    /// <param name="userName">會員想使用的用戶名</param>
    /// <returns>不能使用的原因；可以使用時為 null</returns>
    public static string? GetNewUserNameError(string? userName)
    {
        if (IsReservedUserName(userName))
        {
            return ReservedUserNameMessage;
        }

        return userName?.Length > Parameters.UserNameLength ? UserNameTooLongMessage : null;
    }

    /// <inheritdoc />
    public async Task<string?> ChangeUserNameAsync(InvolverUser user, string newUserName, CancellationToken cancellationToken = default)
    {
        if (GetNewUserNameError(newUserName) is { } userNameError)
        {
            return userNameError;
        }

        if (await context.Profiles.AnyAsync(p => p.UserName == newUserName && p.ProfileID != user.Id, cancellationToken))
        {
            return "已有重複的用戶名";
        }

        // UserManager 與 context 是同一個 DbContext，兩邊的更新在同一個交易內完成
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var result = await userManager.SetUserNameAsync(user, newUserName);
        if (!result.Succeeded)
        {
            return string.Join("；", result.Errors.Select(e => e.Description));
        }

        await context.Profiles
            .Where(p => p.ProfileID == user.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.UserName, newUserName)
                .SetProperty(p => p.CanChangeUserName, false), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <inheritdoc />
    public async Task<string> CreateUserNameFromEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        // 「'」「!」等字元在 Email 合法，但不能用在用戶名
        var allowedCharacters = userManager.Options.User.AllowedUserNameCharacters;
        var baseName = string.Concat(email
            .TakeWhile(c => c != '@')
            .Where(c => string.IsNullOrEmpty(allowedCharacters) || allowedCharacters.Contains(c))
            .Take(Parameters.UserNameLength));
        if (baseName.Length == 0)
        {
            baseName = FallbackUserName;
        }

        // 每試一次多一位數字，很快就會找到沒有人使用的。最後一個不再檢查，建立帳號時 Identity 會再確認一次
        var userName = baseName;
        for (var digits = MinSuffixDigits; digits <= MaxSuffixDigits && await IsUserNameTakenAsync(userName, exceptUserId: null, cancellationToken); digits++)
        {
            // 不加連字號：「deleted」加上「-數字」會變成系統保留的開頭
            var suffix = RandomNumberGenerator.GetString("0123456789", digits);
            userName = $"{baseName[..Math.Min(baseName.Length, Parameters.UserNameLength - suffix.Length)]}{suffix}";
        }

        return userName;
    }

    /// <inheritdoc />
    public async Task AnonymizeAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var anonymousName = await GetAnonymousNameAsync(user, cancellationToken);

        // 外部登入、角色、Claims 與驗證 Token 都移除，帳號無法再登入
        foreach (var login in await userManager.GetLoginsAsync(user))
        {
            await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
        }

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Count > 0)
        {
            await userManager.RemoveFromRolesAsync(user, roles);
        }

        var claims = await userManager.GetClaimsAsync(user);
        if (claims.Count > 0)
        {
            await userManager.RemoveClaimsAsync(user, claims);
        }

        await context.UserTokens
            .Where(t => t.UserId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        user.UserName = anonymousName;
        user.NormalizedUserName = userManager.NormalizeName(anonymousName);
        user.Email = $"{user.Id}@{DeletedEmailDomain}";
        user.NormalizedEmail = userManager.NormalizeEmail(user.Email);
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.TwoFactorEnabled = false;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;

        // 換掉 SecurityStamp，其他裝置上的登入狀態會失效
        await userManager.UpdateSecurityStampAsync(user);

        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"匿名化使用者 '{user.Id}' 失敗：{string.Join("；", result.Errors.Select(e => e.Description))}");
        }

        // Profile 保留（作品、留言、流水帳都指向它），只清掉個人資料
        await context.Profiles
            .Where(p => p.ProfileID == user.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.UserName, anonymousName)
                .SetProperty(p => p.Introduction, (string?)null)
                .SetProperty(p => p.ImageUrl, (string?)null)
                .SetProperty(p => p.BannerImageUrl, (string?)null)
                .SetProperty(p => p.CanChangeUserName, false), cancellationToken);

        // 只屬於本人的私人紀錄直接刪除：通知、瀏覽紀錄
        await context.Notifications
            .Where(n => n.ProfileID == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        await context.Set<ArticleViewer>()
            .Where(v => v.ProfileID == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        await context.Set<NovelViewer>()
            .Where(v => v.ProfileID == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        // 清單與喜歡（Issue #286）：外鍵是 NoAction，先刪清單裡的作品再刪清單
        await context.ContentListItems
            .Where(i => i.ContentList!.ProfileId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        await context.ContentLists
            .Where(l => l.ProfileId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        await context.ContentLikes
            .Where(l => l.ProfileId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        // 核心讀者身分（Issue #340）：帳號刪除後留言不再顯示核心讀者標記
        await context.CoreReaders
            .Where(c => c.ProfileId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        // 作品的成員身分（Issue #396）：刪除後不占成員名額
        await context.NovelMembers
            .Where(m => m.ProfileId == user.Id)
            .ExecuteDeleteAsync(cancellationToken);

        // 角色投稿（Issue #340）：沒有採用的投稿作者不能使用，跟著帳號刪除；採用的角色依授權保留，原創者顯示匿名化後的名稱
        await context.CharacterSubmissions
            .Where(s => s.ProfileId == user.Id && s.Status != CharacterSubmissionStatus.Adopted)
            .ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// 決定匿名化後的用戶名。通常取 ID 的前 12 碼；已經有人使用時改用完整的 ID，再不行就用隨機值，刪除帳號不會因為撞名而失敗
    /// </summary>
    /// <param name="user">要刪除的使用者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>AspNetUsers 與 Profiles 都沒有其他人使用的用戶名</returns>
    private async Task<string> GetAnonymousNameAsync(InvolverUser user, CancellationToken cancellationToken)
    {
        var id = user.Id.Replace("-", string.Empty);
        string[] candidates = [$"{DeletedUserNamePrefix}{id[..12]}", $"{DeletedUserNamePrefix}{id}"];
        foreach (var name in candidates)
        {
            if (!await IsUserNameTakenAsync(name, user.Id, cancellationToken))
            {
                return name;
            }
        }

        return $"{DeletedUserNamePrefix}{Guid.NewGuid():N}";
    }

    /// <summary>
    /// 用戶名是否已經有人使用，AspNetUsers 與 Profiles 都要檢查
    /// </summary>
    /// <param name="userName">用戶名</param>
    /// <param name="exceptUserId">不算在內的帳號；沒有時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>已經有人使用時為 true</returns>
    private async Task<bool> IsUserNameTakenAsync(string userName, string? exceptUserId, CancellationToken cancellationToken)
    {
        var normalizedName = userManager.NormalizeName(userName);
        return await context.Users.AnyAsync(u => u.NormalizedUserName == normalizedName && u.Id != exceptUserId, cancellationToken)
            || await context.Profiles.AnyAsync(p => p.UserName == userName && p.ProfileID != exceptUserId, cancellationToken);
    }
}
