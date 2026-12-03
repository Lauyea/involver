using Involver.Authorization.Admin;
using Involver.Models.ViewModels;
using Involver.Services.Admin;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Areas.Admin.Pages.Achievements;

/// <summary>
/// 匯入成就 JSON：上傳後先預覽新增、修改、不變與錯誤，確認後才寫入。以代碼比對，預設不刪除檔案裡沒有的成就
/// </summary>
/// <param name="catalogService">成就管理</param>
[Authorize(Policy = AdminPolicies.Achievements)]
public class ImportModel(IAchievementCatalogService catalogService) : AdminPageModel
{
    /// <summary>
    /// 上傳的 JSON 檔
    /// </summary>
    [BindProperty]
    public IFormFile Upload { get; set; }

    /// <summary>
    /// 預覽過的 JSON 內容（確認匯入時再送一次，重新驗證）
    /// </summary>
    [BindProperty]
    public string Json { get; set; }

    /// <summary>
    /// 刪除檔案裡沒有、也沒有人擁有的成就；有人擁有的改為停發
    /// </summary>
    [BindProperty]
    public bool RemoveMissing { get; set; }

    /// <summary>
    /// 預覽結果；還沒上傳時為 null
    /// </summary>
    public AchievementImportPreview Preview { get; private set; }

    /// <summary>
    /// 顯示上傳表單
    /// </summary>
    public void OnGet()
    {
    }

    /// <summary>
    /// 讀取上傳的檔案並預覽
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>本頁與預覽</returns>
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken cancellationToken)
    {
        if (Upload is null || Upload.Length == 0)
        {
            Preview = new AchievementImportPreview { FileError = "請選擇 JSON 檔" };
            return Page();
        }

        if (Upload.Length > AchievementCatalogService.MaxJsonLength)
        {
            Preview = new AchievementImportPreview { FileError = "檔案太大" };
            return Page();
        }

        using var reader = new StreamReader(Upload.OpenReadStream());
        Json = await reader.ReadToEndAsync(cancellationToken);
        Preview = await catalogService.PreviewImportAsync(Json, cancellationToken);
        return Page();
    }

    /// <summary>
    /// 確認匯入
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成功時回到列表；有錯誤時留在預覽</returns>
    public async Task<IActionResult> OnPostImportAsync(CancellationToken cancellationToken)
    {
        var (result, preview) = await catalogService.ImportAsync(Json, RemoveMissing, cancellationToken);
        if (result is null)
        {
            Preview = preview;
            return Page();
        }

        StatusMessage = $"已匯入：新增 {result.Created}、修改 {result.Updated}、刪除 {result.Deleted}、停發 {result.Deactivated}。";
        return RedirectToPage("./Index");
    }
}
