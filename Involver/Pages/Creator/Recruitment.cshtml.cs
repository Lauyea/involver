using System.Text;

using DataAccess.Common;
using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Creator;

/// <summary>
/// 創作者中心的角色募集（Issue #340）：設定需要的角色與世界的限制（角色卡格式是系列共用的），
/// 採用或退回核心讀者的投稿，並標記採用的角色在哪一章出場；採用的角色可以匯出成 Markdown
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
public class RecruitmentModel(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : CreatorPageModel(userManager)
{
    /// <summary>
    /// 支線小說 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int NovelId { get; set; }

    /// <summary>
    /// 募集的設定
    /// </summary>
    [BindProperty]
    public RecruitmentInput Input { get; set; } = new();

    /// <summary>
    /// 頁面資料
    /// </summary>
    public RecruitmentEditor Editor { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 顯示募集的設定與投稿
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；不是自己系列裡的支線時 404</returns>
    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Editor = await recruitmentService.GetEditorAsync(UserId, NovelId, cancellationToken);
        if (Editor == null)
        {
            return NotFound();
        }

        Input = Editor.Input;
        return Page();
    }

    /// <summary>
    /// 儲存募集的設定
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；失敗時重新顯示</returns>
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken cancellationToken)
    {
        var result = await recruitmentService.SaveAsync(UserId, NovelId, Input, cancellationToken);
        if (!result.Succeeded)
        {
            Editor = await recruitmentService.GetEditorAsync(UserId, NovelId, cancellationToken);
            if (Editor == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.ErrorMessage);
            return Page();
        }

        StatusMessage = Input.IsOpen ? "已儲存，核心讀者現在可以投稿。" : "已儲存，募集目前不開放投稿。";
        return RedirectToPage(new { novelId = NovelId });
    }

    /// <summary>
    /// 採用或退回一則投稿
    /// </summary>
    /// <param name="submissionId">投稿 ID</param>
    /// <param name="adopt">true 為採用</param>
    /// <param name="note">給投稿人的話</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostReviewAsync(int submissionId, bool adopt, string note, CancellationToken cancellationToken)
    {
        var result = await recruitmentService.ReviewAsync(UserId, submissionId, adopt, note, cancellationToken);
        StatusMessage = result.Succeeded
            ? adopt ? "已採用，並通知了投稿人。角色出場時，記得在下方標記章節。" : "已回覆投稿人，謝謝對方的投稿。"
            : $"錯誤：{result.ErrorMessage}";
        return RedirectToPage(null, null, new { novelId = NovelId }, $"submission-{submissionId}");
    }

    /// <summary>
    /// 標記採用的角色在某一章出場
    /// </summary>
    /// <param name="submissionId">投稿 ID</param>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostAppearanceAsync(int submissionId, int episodeId, CancellationToken cancellationToken)
    {
        var result = await recruitmentService.AddAppearanceAsync(UserId, submissionId, episodeId, cancellationToken);
        StatusMessage = result.Succeeded ? "已標記出場，章節會標明原創者，並通知了投稿人。" : $"錯誤：{result.ErrorMessage}";
        return RedirectToPage(null, null, new { novelId = NovelId }, $"submission-{submissionId}");
    }

    /// <summary>
    /// 取消一筆出場標記
    /// </summary>
    /// <param name="appearanceId">出場紀錄 ID</param>
    /// <param name="submissionId">投稿 ID（回到原本的位置）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁</returns>
    public async Task<IActionResult> OnPostRemoveAppearanceAsync(int appearanceId, int submissionId, CancellationToken cancellationToken)
    {
        var result = await recruitmentService.RemoveAppearanceAsync(UserId, appearanceId, cancellationToken);
        StatusMessage = result.Succeeded ? "已取消出場標記。" : $"錯誤：{result.ErrorMessage}";
        return RedirectToPage(null, null, new { novelId = NovelId }, $"submission-{submissionId}");
    }

    /// <summary>
    /// 把採用的角色匯出成 Markdown，可以交給自己的寫作工具或 LLM 參考。
    /// 只匯出採用的角色：條款規定沒有被採用的投稿，作者不得使用
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>檔案；不是自己系列裡的支線，或還沒有採用的角色時 404</returns>
    public async Task<IActionResult> OnGetExportAdoptedAsync(CancellationToken cancellationToken)
    {
        Editor = await recruitmentService.GetEditorAsync(UserId, NovelId, cancellationToken);
        if (Editor == null)
        {
            return NotFound();
        }

        var submissions = Editor.Submissions
            .Where(s => s.Status == CharacterSubmissionStatus.Adopted)
            .OrderBy(s => s.CreatedAt)
            .ToList();
        if (submissions.Count == 0)
        {
            return NotFound();
        }

        const string heading = "採用的角色";
        var text = CharacterCardFormat.RenderSubmissionsMarkdown(Editor.NovelTitle, heading, submissions);
        return File(
            Encoding.UTF8.GetBytes(text),
            "text/markdown; charset=utf-8",
            CharacterCardFormat.FileName($"{heading}-{Editor.NovelTitle}", "md"));
    }
}
