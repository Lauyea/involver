using System.Globalization;

using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 角色卡的匯入與匯出：解析與產生都在 <see cref="CharacterCardFormat"/>，這裡只檢查權限。
/// 匯入只回傳解析結果給頁面填進表單，不存檔；存檔仍走頁面的表單送出
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
[Route("api/v1")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class CharacterCardsApiController(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : ControllerBase
{
    /// <summary>
    /// 請求內容的大小上限（位元組）：匯入的字數上限換成 UTF-8 再留一些空間給 JSON
    /// </summary>
    private const long MaxRequestBytes = (CharacterCardFormat.MaxImportLength * 3) + 64_000;

    /// <summary>
    /// 匯入的內容
    /// </summary>
    public sealed class CardTextRequest
    {
        /// <summary>檔案或貼上的 Markdown／JSON</summary>
        public string Text { get; set; }
    }

    /// <summary>
    /// 要匯出的角色卡格式
    /// </summary>
    public sealed class CardFieldsRequest
    {
        /// <summary>編輯中的欄位</summary>
        public List<CharacterFieldInput> Fields { get; set; } = [];

        /// <summary>md 或 json</summary>
        public string Format { get; set; }
    }

    /// <summary>
    /// 解析作者匯入的角色卡格式（檔案、貼上或文字模式），不存檔
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="request">內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>整理後的欄位、提醒或失敗原因；不是自己的系列時 404</returns>
    [HttpPost("series/{seriesId:int}/character-card/imports")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> CreateFormatImportAsync(int seriesId, [FromBody] CardTextRequest request, CancellationToken cancellationToken)
    {
        var editor = await recruitmentService.GetCardEditorAsync(userManager.GetUserId(User), seriesId, cancellationToken);
        if (editor == null)
        {
            return NotFound();
        }

        var result = CharacterCardFormat.ImportFormat(request?.Text);
        return Ok(new { result.ErrorMessage, result.Fields, result.Warnings });
    }

    /// <summary>
    /// 把編輯中的角色卡格式轉成 Markdown 或 JSON（下載、複製或文字模式），不存檔
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="request">欄位與格式</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>內容與建議的檔名；不是自己的系列時 404</returns>
    [HttpPost("series/{seriesId:int}/character-card/exports")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> CreateFormatExportAsync(int seriesId, [FromBody] CardFieldsRequest request, CancellationToken cancellationToken)
    {
        var editor = await recruitmentService.GetCardEditorAsync(userManager.GetUserId(User), seriesId, cancellationToken);
        if (editor == null)
        {
            return NotFound();
        }

        var fields = CharacterCard.Normalize(request?.Fields ?? []);
        var isJson = string.Equals(request?.Format, "json", StringComparison.OrdinalIgnoreCase);
        var text = isJson
            ? CharacterCardFormat.RenderFormatJson(editor.SeriesTitle, fields)
            : CharacterCardFormat.RenderFormatMarkdown(editor.SeriesTitle, fields);
        return Ok(new { text, fileName = CharacterCardFormat.FileName($"角色卡格式-{editor.SeriesTitle}", isJson ? "json" : "md") });
    }

    /// <summary>
    /// 解析核心讀者匯入的角色卡，對應到募集目前的欄位，不存檔
    /// </summary>
    /// <param name="novelId">支線小說 ID</param>
    /// <param name="request">內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>各欄位的內容、對不上的欄位或失敗原因；沒有募集時 404，不是核心讀者時 403</returns>
    [HttpPost("recruitments/{novelId:int}/card-imports")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> CreateCardImportAsync(int novelId, [FromBody] CardTextRequest request, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Unauthorized();
        }

        var view = await recruitmentService.GetPublicAsync(novelId, userId, cancellationToken);
        if (view == null)
        {
            return NotFound();
        }

        if (!view.CanUseCard)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var result = CharacterCardFormat.ImportCard(request?.Text, view.Fields);
        return Ok(new
        {
            result.ErrorMessage,
            result.CharacterName,
            result.Values,
            result.Unmatched,
            result.Truncated,
            result.Warnings,

            // Ticks 超過 JavaScript 的安全整數，用字串才能和頁面上的版本比對
            FieldsVersion = view.FieldsVersion.ToString(CultureInfo.InvariantCulture),
        });
    }
}
