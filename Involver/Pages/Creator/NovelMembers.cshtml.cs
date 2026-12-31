using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的作品成員（Issue #396）：產生邀請連結、看成員名單、移除成員。只能管理自己的作品；其他一律回 404
/// </summary>
/// <param name="memberService">作品成員服務</param>
/// <param name="userManager">帳號管理</param>
public class NovelMembersModel(INovelMemberService memberService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 小說 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int NovelId { get; set; }

    /// <summary>
    /// 成員與邀請連結
    /// </summary>
    public NovelMemberPageData Data { get; private set; }

    /// <summary>
    /// 完整的邀請連結；還沒產生時為 null
    /// </summary>
    public string InviteUrl { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示成員與邀請連結
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己的作品時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Data = await memberService.GetPageAsync(UserId, NovelId, cancellationToken);
        if (Data == null)
        {
            return NotFound();
        }

        InviteUrl = Data.InviteToken == null
            ? null
            : Url.Page("/Novels/Join", pageHandler: null, values: new { token = Data.InviteToken }, protocol: Request.Scheme);
        return Page();
    }

    /// <summary>
    /// 產生新的邀請連結，舊連結失效
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；不是自己的作品時 404</returns>
    public async Task<IActionResult> OnPostInviteAsync(CancellationToken cancellationToken)
    {
        if (!await memberService.ResetInviteAsync(UserId, NovelId, cancellationToken))
        {
            return NotFound();
        }

        StatusMessage = "已產生新的邀請連結，之前的連結不能再使用。";
        return RedirectToPage(new { novelId = NovelId });
    }

    /// <summary>
    /// 移除一位成員，邀請連結同時失效
    /// </summary>
    /// <param name="profileId">要移除的成員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostRemoveAsync(string profileId, CancellationToken cancellationToken)
    {
        var removed = await memberService.RemoveAsync(UserId, NovelId, profileId, cancellationToken);
        StatusMessage = removed
            ? "已移除成員並通知本人。邀請連結已經失效，要再邀請別人請產生新的連結。"
            : "這位會員已經不是成員。";
        return RedirectToPage(new { novelId = NovelId });
    }
}
