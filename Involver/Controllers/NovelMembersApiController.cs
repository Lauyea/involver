using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels.Api;
using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Controllers;

/// <summary>
/// 作品的成員與邀請連結（Issue #396），給作品頁的成員名單對話框使用。
/// 名單只有作者與成員看得到，移除成員與邀請連結只有作者可以；其他人一律 404，看不出作品有沒有成員
/// </summary>
/// <param name="context">資料庫</param>
/// <param name="memberService">作品成員服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1/novels/{novelId:int}")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class NovelMembersApiController(
    ApplicationDbContext context,
    INovelMemberService memberService,
    UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 取得成員名單
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成員名單；不是作者也不是成員時 404</returns>
    [HttpGet("members")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> GetMembersAsync(int novelId, CancellationToken cancellationToken) => GetRosterAsync(novelId, cancellationToken);

    /// <summary>
    /// 作者移除成員，邀請連結同時失效。對方已經退出時不做任何事，照樣回傳目前的名單
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="profileId">要移除的成員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>移除後的名單；不是作者時 404</returns>
    [HttpDelete("members/{profileId}")]
    public async Task<IActionResult> RemoveMemberAsync(int novelId, string profileId, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (!await context.Novels.AnyAsync(n => n.NovelID == novelId && n.ProfileID == userId && !n.IsDeleted, cancellationToken))
        {
            return NotFound();
        }

        await memberService.RemoveAsync(userId, novelId, profileId, cancellationToken);
        return await GetRosterAsync(novelId, cancellationToken);
    }

    /// <summary>
    /// 成員退出作品。已經不是成員時也回傳成功
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>接著要到的頁面</returns>
    [AllowBannedMember("只會減少影響")]
    [HttpDelete("members/me")]
    public async Task<IActionResult> LeaveAsync(int novelId, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        await memberService.LeaveAsync(novelId, userId, cancellationToken);
        var canRead = await context.Novels
            .WhereReadable(User.ToContentViewer(userId))
            .AnyAsync(n => n.NovelID == novelId, cancellationToken);

        return Ok(new LeaveNovelDto(canRead
            ? Url?.Page("/Novels/Details", new { area = string.Empty, id = novelId })
            : Url?.Page("/Profile/Follow", new { area = "Identity", id = userId })));
    }

    /// <summary>
    /// 作者產生新的邀請連結；原本有的話，舊連結失效
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>帶有新連結的名單；不是作者時 404</returns>
    [HttpPost("invite")]
    public async Task<IActionResult> CreateInviteAsync(int novelId, CancellationToken cancellationToken)
    {
        return await memberService.ResetInviteAsync(userManager.GetUserId(User), novelId, cancellationToken)
            ? await GetRosterAsync(novelId, cancellationToken)
            : NotFound();
    }

    /// <summary>
    /// 目前的使用者看到的名單
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成員名單；不是作者也不是成員時 404</returns>
    private async Task<IActionResult> GetRosterAsync(int novelId, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        var roster = await memberService.GetRosterAsync(novelId, userId, cancellationToken);
        if (roster == null)
        {
            return NotFound();
        }

        var isPrivate = roster.Visibility == NovelVisibility.MembersOnly;
        return Ok(new NovelMembersDto(
            IsAuthor: roster.Author.ProfileId == userId,
            IsPrivate: isPrivate,
            IsRestricted: isPrivate || roster.CommentPolicy == NovelCommentPolicy.MembersOnly,
            InviteUrl: roster.InviteToken == null
                ? null
                : Url?.Page("/Novels/Join", pageHandler: null, values: new { area = string.Empty, token = roster.InviteToken }, protocol: Request.Scheme),
            ToDto(roster.Author, userId),
            [.. roster.Members.Select(m => ToDto(m, userId))]));
    }

    /// <summary>
    /// 轉成 API 回傳的格式
    /// </summary>
    /// <param name="person">作者或成員</param>
    /// <param name="userId">目前的使用者</param>
    /// <returns>成員資料</returns>
    private NovelMemberDto ToDto(NovelRosterPerson person, string userId) => new(
        person.ProfileId,
        person.UserName,
        ImagePlaceholder.AvatarOrDefault(person.ImageUrl, person.ProfileId),
        Url?.Page("/Profile/Index", new { area = "Identity", id = person.ProfileId }),
        person.ProfileId == userId);
}
