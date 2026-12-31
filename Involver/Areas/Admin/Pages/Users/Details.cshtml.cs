using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;

using Involver.Authorization.Admin;
using Involver.Authorization.Profile;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages.Users;

/// <summary>
/// 用戶詳細資料：任命角色、設定特約作家、封鎖與撤銷投票。所有變更都寫入管理者操作紀錄
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="userManager">帳號管理</param>
/// <param name="roleManager">角色管理</param>
/// <param name="signInManager">登入管理，用來更新操作者自己的登入狀態</param>
/// <param name="authorizationService">授權服務</param>
/// <param name="auditService">管理者操作紀錄</param>
/// <param name="voteRevocation">撤銷、恢復用戶的投票</param>
[Authorize(Policy = AdminPolicies.Users)]
public class DetailsModel(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    RoleManager<IdentityRole> roleManager,
    SignInManager<InvolverUser> signInManager,
    IAuthorizationService authorizationService,
    IAdminAuditService auditService,
    IVoteRevocationService voteRevocation) : AdminPageModel
{
    /// <summary>
    /// 表單沒有帶要變成哪個狀態時的說明
    /// </summary>
    private const string MissingTargetMessage = "錯誤：沒有指定要變更的狀態，請重新整理頁面後再試一次。";

    /// <summary>
    /// 封鎖時是否同時撤銷這個帳號的投票
    /// </summary>
    [BindProperty]
    public bool RevokeVotes { get; set; }

    /// <summary>
    /// 用戶的投票狀況
    /// </summary>
    public VoteRevocationSummary Votes { get; private set; }

    /// <summary>
    /// 用戶 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Id { get; set; }

    /// <summary>
    /// 要任命的角色
    /// </summary>
    [BindProperty]
    public string Role { get; set; }

    /// <summary>
    /// 用戶資料
    /// </summary>
    public Profile Profile { get; private set; }

    /// <summary>
    /// Email
    /// </summary>
    public string Email { get; private set; }

    /// <summary>
    /// 目前的角色
    /// </summary>
    public IList<string> Roles { get; private set; } = [];

    /// <summary>
    /// 作品數
    /// </summary>
    public int NovelCount { get; private set; }

    /// <summary>
    /// 文章數
    /// </summary>
    public int ArticleCount { get; private set; }

    /// <summary>
    /// 目前的使用者能否任命角色
    /// </summary>
    public bool CanAssignRoles { get; private set; }

    /// <summary>
    /// 這位用戶的最近幾筆管理操作紀錄；沒有撥款權限時不含撥款
    /// </summary>
    public List<AdminAuditLog> RecentLogs { get; private set; } = [];

    /// <summary>
    /// 載入用戶資料
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；找不到用戶時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        return await LoadAsync(cancellationToken) ? Page() : NotFound();
    }

    /// <summary>
    /// 封鎖或解除封鎖。封鎖時可以同時撤銷投票；解除封鎖時恢復被撤銷的票（撤銷的理由就是封鎖）。
    /// 不能封鎖自己，也不能直接封鎖有管理角色的用戶。
    /// 要變成哪個狀態由表單指定，已經是那個狀態時（例如別的管理者先處理了）不做任何變更
    /// </summary>
    /// <param name="banned">true 是封鎖，false 是解除封鎖</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostSetBannedAsync(bool? banned, CancellationToken cancellationToken)
    {
        if (banned is not { } target)
        {
            StatusMessage = MissingTargetMessage;
            return RedirectToPage(new { Id });
        }

        var profile = await context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == Id, cancellationToken);
        if (profile == null)
        {
            return NotFound();
        }

        if (profile.ProfileID == userManager.GetUserId(User))
        {
            StatusMessage = "錯誤：不能封鎖自己。";
            return RedirectToPage(new { Id });
        }

        // 被封鎖的帳號不能使用後台。管理角色要先由用戶管理員移除，才不會有人用封鎖把其他管理者擋在外面
        if (target && await HasAdminRoleAsync(profile.ProfileID, cancellationToken))
        {
            StatusMessage = "錯誤：這位用戶有管理角色，請先移除角色再封鎖。";
            return RedirectToPage(new { Id });
        }

        // 封鎖、撤銷或恢復投票與稽核紀錄一起成功或失敗
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 條件式更新：同時送出時只有一個請求會變更，另一個當作已經處理過
        var changed = await context.Profiles
            .Where(p => p.ProfileID == profile.ProfileID && p.Banned != target)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Banned, target), cancellationToken);
        if (changed == 0)
        {
            StatusMessage = target
                ? $"{profile.UserName} 已經是封鎖狀態，沒有變更。"
                : $"{profile.UserName} 沒有被封鎖，沒有變更。";
            return RedirectToPage(new { Id });
        }

        await auditService.AddAsync(
            target ? AdminAuditAction.UserBanned : AdminAuditAction.UserUnbanned,
            "User", profile.ProfileID,
            before: $"{profile.UserName}：{(target ? "正常" : "封鎖")}",
            after: target ? "封鎖" : "正常",
            cancellationToken: cancellationToken);

        var voteMessage = target
            ? (RevokeVotes ? await RevokeVotesAsync(profile.ProfileID, profile.UserName, cancellationToken) : string.Empty)
            : await RestoreVotesAsync(profile.ProfileID, profile.UserName, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        StatusMessage = (target ? $"已封鎖 {profile.UserName}。" : $"已解除封鎖 {profile.UserName}。") + voteMessage;
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 撤銷已封鎖用戶的投票（封鎖時沒有勾選撤銷，或在這個功能之前就被封鎖的用戶）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostRevokeVotesAsync(CancellationToken cancellationToken)
    {
        var profile = await context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == Id, cancellationToken);
        if (profile == null)
        {
            return NotFound();
        }

        // 只撤銷被封鎖的帳號：撤銷的票在解除封鎖時恢復，沒有封鎖的帳號撤銷了就沒有機會恢復
        if (!profile.Banned)
        {
            StatusMessage = "錯誤：只能撤銷已封鎖用戶的投票。";
            return RedirectToPage(new { Id });
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var voteMessage = await RevokeVotesAsync(profile.ProfileID, profile.UserName, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        StatusMessage = string.IsNullOrEmpty(voteMessage) ? "沒有可以撤銷的票。" : voteMessage.Trim();
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 撤銷投票並加入稽核紀錄（由呼叫端 SaveChanges）
    /// </summary>
    /// <param name="profileId">用戶 ID</param>
    /// <param name="userName">用戶名稱</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>給管理者看的結果訊息（開頭有空格）；沒有票時為空字串</returns>
    private async Task<string> RevokeVotesAsync(string profileId, string userName, CancellationToken cancellationToken)
    {
        var result = await voteRevocation.RevokeAsync(profileId, DateTime.UtcNow, cancellationToken);
        if (result.Votes == 0)
        {
            return string.Empty;
        }

        await auditService.AddAsync(
            AdminAuditAction.VotesRevoked, "User", profileId,
            before: userName,
            after: $"撤銷 {result.Votes} 票、{result.Coins:N0} In 幣",
            cancellationToken: cancellationToken);
        var ended = result.EndedVotings > 0 ? $"，已通知 {result.EndedVotings} 個已結束投票的作者" : string.Empty;
        return $" 已撤銷 {result.Votes} 票（{result.Coins:N0} In 幣）{ended}。";
    }

    /// <summary>
    /// 恢復被撤銷的投票並加入稽核紀錄（由呼叫端 SaveChanges）
    /// </summary>
    /// <param name="profileId">用戶 ID</param>
    /// <param name="userName">用戶名稱</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>給管理者看的結果訊息（開頭有空格）；沒有票時為空字串</returns>
    private async Task<string> RestoreVotesAsync(string profileId, string userName, CancellationToken cancellationToken)
    {
        var result = await voteRevocation.RestoreAsync(profileId, DateTime.UtcNow, cancellationToken);
        if (result.Votes == 0)
        {
            return string.Empty;
        }

        await auditService.AddAsync(
            AdminAuditAction.VotesRestored, "User", profileId,
            before: userName,
            after: $"恢復 {result.Votes} 票、{result.Coins:N0} In 幣",
            cancellationToken: cancellationToken);
        return $" 已恢復 {result.Votes} 票（{result.Coins:N0} In 幣）。";
    }

    /// <summary>
    /// 設定或取消特約作家。要變成哪個狀態由表單指定，已經是那個狀態時不做任何變更
    /// </summary>
    /// <param name="professional">true 是設為特約作家，false 是取消</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostSetProfessionalAsync(bool? professional, CancellationToken cancellationToken)
    {
        if (professional is not { } target)
        {
            StatusMessage = MissingTargetMessage;
            return RedirectToPage(new { Id });
        }

        var profile = await context.Profiles.FirstOrDefaultAsync(p => p.ProfileID == Id, cancellationToken);
        if (profile == null)
        {
            return NotFound();
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var changed = await context.Profiles
            .Where(p => p.ProfileID == profile.ProfileID && p.Professional != target)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Professional, target), cancellationToken);
        if (changed == 0)
        {
            StatusMessage = target
                ? $"{profile.UserName} 已經是特約作家，沒有變更。"
                : $"{profile.UserName} 不是特約作家，沒有變更。";
            return RedirectToPage(new { Id });
        }

        await auditService.AddAsync(
            target ? AdminAuditAction.ProfessionalGranted : AdminAuditAction.ProfessionalRevoked,
            "User", profile.ProfileID,
            before: $"{profile.UserName}：{(target ? "一般作者" : "特約作家")}",
            after: target ? "特約作家" : "一般作者",
            cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        StatusMessage = target ? $"已將 {profile.UserName} 設為特約作家。" : $"已取消 {profile.UserName} 的特約作家。";
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 任命角色（只有用戶管理員可以操作）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostAddRoleAsync(CancellationToken cancellationToken)
    {
        if (!(await authorizationService.AuthorizeAsync(User, AdminPolicies.RoleAssignment)).Succeeded)
        {
            return Forbid();
        }

        StatusMessage = await RoleAssignment.AddAsync(context, userManager, roleManager, signInManager, auditService, User, Id, Role, cancellationToken);
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 移除角色（只有用戶管理員可以操作）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到本頁</returns>
    public async Task<IActionResult> OnPostRemoveRoleAsync(CancellationToken cancellationToken)
    {
        if (!(await authorizationService.AuthorizeAsync(User, AdminPolicies.RoleAssignment)).Succeeded)
        {
            return Forbid();
        }

        StatusMessage = await RoleAssignment.RemoveAsync(context, userManager, signInManager, auditService, User, Id, Role, cancellationToken);
        return RedirectToPage(new { Id });
    }

    /// <summary>
    /// 用戶有沒有任何管理角色
    /// </summary>
    /// <param name="userId">用戶 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有任一角色時為 true</returns>
    private Task<bool> HasAdminRoleAsync(string userId, CancellationToken cancellationToken)
    {
        return context.UserRoles
            .Where(ur => ur.UserId == userId)
            .Join(context.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .AnyAsync(name => AdminPolicies.AllRoles.Contains(name), cancellationToken);
    }

    private async Task<bool> LoadAsync(CancellationToken cancellationToken)
    {
        Profile = await context.Profiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProfileID == Id, cancellationToken);
        if (Profile == null)
        {
            return false;
        }

        var user = await userManager.FindByIdAsync(Id);
        Email = user?.Email;
        Roles = user == null ? [] : (await userManager.GetRolesAsync(user)).OrderBy(r => r).ToList();
        NovelCount = await context.Novels.CountAsync(n => n.ProfileID == Id && !n.IsDeleted, cancellationToken);
        ArticleCount = await context.Articles.CountAsync(a => a.ProfileID == Id && !a.IsDeleted, cancellationToken);
        CanAssignRoles = (await authorizationService.AuthorizeAsync(User, AdminPolicies.RoleAssignment)).Succeeded;
        Votes = await voteRevocation.GetSummaryAsync(Id, cancellationToken);

        // 撥款紀錄有金額與備註，只給看得到撥款頁的人；在查詢就排除，才會補滿筆數
        var canViewPayouts = (await authorizationService.AuthorizeAsync(User, AdminPolicies.Payouts)).Succeeded;
        RecentLogs = await context.AdminAuditLogs
            .Where(l => l.TargetType == "User" && l.TargetId == Id)
            .Where(l => canViewPayouts || l.Action != AdminAuditAction.PayoutMarkedPaid)
            .OrderByDescending(l => l.CreatedAt)
            .Take(10)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return true;
    }
}

/// <summary>
/// 任命、移除角色的共用邏輯（用戶詳細資料、任命管理兩頁共用）
/// </summary>
public static class RoleAssignment
{
    /// <summary>
    /// 任命角色；角色不存在時先建立
    /// </summary>
    /// <returns>給管理者看的結果訊息</returns>
    public static async Task<string> AddAsync(
        ApplicationDbContext context,
        UserManager<InvolverUser> userManager,
        RoleManager<IdentityRole> roleManager,
        SignInManager<InvolverUser> signInManager,
        IAdminAuditService auditService,
        System.Security.Claims.ClaimsPrincipal currentUser,
        string userId,
        string role,
        CancellationToken cancellationToken)
    {
        if (!AdminPolicies.AllRoles.Contains(role))
        {
            return "錯誤：角色不正確。";
        }

        var user = await userManager.FindByIdAsync(userId ?? string.Empty);
        if (user == null)
        {
            return "錯誤：找不到用戶。";
        }

        if (await userManager.IsInRoleAsync(user, role))
        {
            return $"錯誤：用戶已經是 {role}。";
        }

        // 任命與稽核紀錄在同一個交易中提交（UserManager 與頁面共用同一個 DbContext）
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (!await roleManager.RoleExistsAsync(role))
        {
            await roleManager.CreateAsync(new IdentityRole(role));
        }

        var result = await userManager.AddToRoleAsync(user, role);
        if (!result.Succeeded)
        {
            return $"錯誤：{string.Join("、", result.Errors.Select(e => e.Description))}";
        }

        var userName = await GetUserNameAsync(context, userId, cancellationToken);
        await auditService.AddAsync(AdminAuditAction.RoleAdded, "User", userId, before: userName, after: role, cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await InvalidateSignInAsync(userManager, signInManager, currentUser, user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return $"已任命 {userName} 為 {role}。";
    }

    /// <summary>
    /// 移除角色。不能移除自己的用戶管理員角色，避免沒有人能再任命
    /// </summary>
    /// <returns>給管理者看的結果訊息</returns>
    public static async Task<string> RemoveAsync(
        ApplicationDbContext context,
        UserManager<InvolverUser> userManager,
        SignInManager<InvolverUser> signInManager,
        IAdminAuditService auditService,
        System.Security.Claims.ClaimsPrincipal currentUser,
        string userId,
        string role,
        CancellationToken cancellationToken)
    {
        if (userId == userManager.GetUserId(currentUser) && role == Profiles.ProfileAdministratorsRole)
        {
            return "錯誤：不能移除自己的用戶管理員角色。";
        }

        var user = await userManager.FindByIdAsync(userId ?? string.Empty);
        if (user == null || string.IsNullOrEmpty(role) || !await userManager.IsInRoleAsync(user, role))
        {
            return "錯誤：用戶沒有這個角色。";
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var result = await userManager.RemoveFromRoleAsync(user, role);
        if (!result.Succeeded)
        {
            return $"錯誤：{string.Join("、", result.Errors.Select(e => e.Description))}";
        }

        var userName = await GetUserNameAsync(context, userId, cancellationToken);
        await auditService.AddAsync(AdminAuditAction.RoleRemoved, "User", userId, before: $"{userName}：{role}", after: "已移除", cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await InvalidateSignInAsync(userManager, signInManager, currentUser, user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return $"已移除 {userName} 的 {role}。";
    }

    /// <summary>
    /// 角色變更後，讓這個帳號現有的登入狀態失效。要在同一個交易裡執行，角色變更與登入失效才會一起成功或失敗。
    /// 後台的每個請求都會檢查（Program.cs 套用的
    /// <see cref="Involver.Areas.Identity.CurrentSignInPageFilter"/>），其他頁面等 Identity 定期檢查。
    /// 變更自己的角色時，接著用新的角色更新登入狀態，才不會在下一頁被登出
    /// </summary>
    /// <param name="userManager">帳號管理</param>
    /// <param name="signInManager">登入管理</param>
    /// <param name="currentUser">操作的人</param>
    /// <param name="user">角色有變更的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    private static async Task InvalidateSignInAsync(
        UserManager<InvolverUser> userManager,
        SignInManager<InvolverUser> signInManager,
        System.Security.Claims.ClaimsPrincipal currentUser,
        InvolverUser user,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await userManager.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            // 丟出例外讓交易復原：角色已經變更、舊的登入卻還有效的狀態不能留下來
            throw new InvalidOperationException($"無法更新登入識別：{string.Join("、", result.Errors.Select(e => e.Code))}");
        }

        if (user.Id == userManager.GetUserId(currentUser))
        {
            await signInManager.RefreshSignInAsync(user);
        }
    }

    private static async Task<string> GetUserNameAsync(ApplicationDbContext context, string userId, CancellationToken cancellationToken)
    {
        return await context.Profiles
            .Where(p => p.ProfileID == userId)
            .Select(p => p.UserName)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken) ?? userId;
    }
}
