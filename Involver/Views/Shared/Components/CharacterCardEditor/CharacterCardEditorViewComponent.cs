using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Views.Shared.Components.CharacterCardEditor;

/// <summary>
/// 系列角色卡格式的編輯器：以分組為單位的可收合卡片、精簡的欄位列、重點欄位開關，
/// 以及「欄位／文字模式／讀者預覽」三個分頁與匯入匯出。由 /js/components/character-card-editor.js 掛載，
/// 儲存時把欄位寫成表單欄位送回頁面，仍由 <see cref="CharacterCard.Normalize"/> 整理
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
public class CharacterCardEditorViewComponent(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : ViewComponent
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// 產生編輯器
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="fields">送出失敗時保留的欄位；null 時顯示系列目前的格式</param>
    /// <returns>View；不是自己的系列時不顯示任何內容</returns>
    public async Task<IViewComponentResult> InvokeAsync(int seriesId, IReadOnlyList<CharacterFieldInput> fields = null)
    {
        var editor = await recruitmentService.GetCardEditorAsync(userManager.GetUserId(UserClaimsPrincipal), seriesId, HttpContext.RequestAborted);
        if (editor == null)
        {
            return Content(string.Empty);
        }

        var current = fields?
            .Where(f => !f.Remove && !string.IsNullOrWhiteSpace(f.Label))
            .Select(f => new CharacterField { Group = f.Group ?? string.Empty, Label = f.Label, Long = f.Long, Hint = f.Hint ?? string.Empty, Featured = f.Featured })
            .ToList()
            ?? [.. editor.Fields];

        return View(new CharacterCardEditorViewModel
        {
            SeriesId = editor.SeriesId,
            SeriesTitle = editor.SeriesTitle,
            FieldsJson = JsonSerializer.Serialize(current, JsonOptions),
            SaveUrl = Url.Page("/Creator/SeriesCharacterCard", new { id = editor.SeriesId }),
            ImportUrl = $"/api/v1/series/{editor.SeriesId}/character-card/imports",
            ExportUrl = $"/api/v1/series/{editor.SeriesId}/character-card/exports",
        });
    }
}

/// <summary>
/// 角色卡格式編輯器的資料
/// </summary>
public class CharacterCardEditorViewModel
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    public int SeriesId { get; init; }

    /// <summary>
    /// 系列標題
    /// </summary>
    public string SeriesTitle { get; init; }

    /// <summary>
    /// 目前的欄位（JSON），由 Vue 在 mounted 讀取
    /// </summary>
    public string FieldsJson { get; init; }

    /// <summary>
    /// 儲存的表單送出網址
    /// </summary>
    public string SaveUrl { get; init; }

    /// <summary>
    /// 解析匯入內容的 API
    /// </summary>
    public string ImportUrl { get; init; }

    /// <summary>
    /// 產生匯出內容的 API
    /// </summary>
    public string ExportUrl { get; init; }
}
