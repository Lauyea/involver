using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的核心讀者（Issue #340）：候選名單只有作者看得到，勾選後直接成為核心讀者並通知本人；
/// 也可以撤銷。只能管理自己的系列；其他一律回 404
/// </summary>
/// <param name="coreReaderService">核心讀者服務</param>
/// <param name="userManager">帳號管理</param>
public class SeriesReadersModel(ICoreReaderService coreReaderService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 候選名單的排序指標
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public CoreReaderSort Sort { get; set; } = CoreReaderSort.Votes;

    /// <summary>
    /// 勾選要設為核心讀者的讀者
    /// </summary>
    [BindProperty]
    public List<string> SelectedIds { get; set; } = [];

    /// <summary>
    /// 目前的核心讀者與候選名單
    /// </summary>
    public CoreReaderPageData Data { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示核心讀者與候選名單
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己的系列時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Data = await coreReaderService.GetPageAsync(UserId, Id, Sort, cancellationToken);
        return Data == null ? NotFound() : Page();
    }

    /// <summary>
    /// 把勾選的候選讀者設為核心讀者
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；不是自己的系列時 404</returns>
    public async Task<IActionResult> OnPostAddAsync(CancellationToken cancellationToken)
    {
        var added = await coreReaderService.AddAsync(UserId, Id, SelectedIds, cancellationToken);
        if (added == null)
        {
            return NotFound();
        }

        StatusMessage = added > 0
            ? $"已把 {added} 位讀者設為核心讀者，並通知了本人。"
            : "沒有新增核心讀者，請勾選候選名單上的讀者。";
        return RedirectToPage(new { id = Id, sort = Sort });
    }

    /// <summary>
    /// 撤銷一位核心讀者
    /// </summary>
    /// <param name="profileId">要撤銷的讀者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostRemoveAsync(string profileId, CancellationToken cancellationToken)
    {
        var removed = await coreReaderService.RemoveAsync(UserId, Id, profileId, cancellationToken);
        StatusMessage = removed
            ? "已撤銷，並用溫和的說法通知了本人。對方已送出的投稿與提案，仍會留給你處理。"
            : "這位讀者已經不是核心讀者。";
        return RedirectToPage(new { id = Id, sort = Sort });
    }
}
