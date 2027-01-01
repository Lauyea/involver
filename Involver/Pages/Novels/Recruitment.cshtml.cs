using System.Text;
using System.Text.Json;

using DataAccess.Data;

using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Novels;

/// <summary>
/// 支線的角色募集頁（Issue #340）：所有人看得到需要的角色與世界的限制；
/// 系列的核心讀者可以填角色卡投稿，也看得到自己投稿的狀態；核心讀者可以下載空白角色卡，交給 LLM 輔助設計後再匯入
/// </summary>
/// <param name="recruitmentService">角色募集服務</param>
/// <param name="userManager">帳號管理</param>
[AllowAnonymous]
public class RecruitmentModel(ICharacterRecruitmentService recruitmentService, UserManager<InvolverUser> userManager) : PageModel
{
    /// <summary>
    /// 支線小說 ID
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    /// <summary>
    /// 角色名稱
    /// </summary>
    [BindProperty]
    public string CharacterName { get; set; }

    /// <summary>
    /// 角色卡各欄位的內容，順序和欄位相同
    /// </summary>
    [BindProperty]
    public List<string> Values { get; set; } = [];

    /// <summary>
    /// 投稿人看到的角色卡版本
    /// </summary>
    [BindProperty]
    public long FieldsVersion { get; set; }

    /// <summary>
    /// 投稿人看到的欄位順序（<see cref="ToLayout"/>）：作者在填寫期間改了格式時，用它把內容填回同名的欄位
    /// </summary>
    [BindProperty]
    public string FieldLayout { get; set; }

    /// <summary>
    /// 送出失敗，而且角色卡的格式和投稿人填寫時不同
    /// </summary>
    public bool IsLayoutChanged => IsPostBack && View != null && View.FieldsVersion != FieldsVersion;

    /// <summary>
    /// 頁面資料
    /// </summary>
    public RecruitmentPublicView View { get; private set; }

    /// <summary>
    /// 操作結果
    /// </summary>
    [TempData]
    public string StatusMessage { get; set; }

    /// <summary>
    /// 剛送出的角色名稱（投稿成功後重新導向時帶 submitted=true）：頁面用它清掉這台裝置暫存的同名草稿；其他時候為 null。
    /// 不用 TempData，因為沒有同意 cookie 的訪客不會寫入 TempData 的 cookie
    /// </summary>
    public string SubmittedCharacterName { get; private set; }

    /// <summary>
    /// 填寫表單的分組（核心讀者可以投稿時才有）
    /// </summary>
    public IReadOnlyList<CharacterCardFormGroup> FormGroups { get; private set; } = [];

    /// <summary>
    /// 空白角色卡的 Markdown，給「複製空白卡」直接寫進剪貼簿；不是核心讀者時為 null
    /// </summary>
    public string BlankCardMarkdown { get; private set; }

    /// <summary>
    /// 這次是送出失敗後重新顯示：表單顯示送出的內容，不用暫存的草稿覆蓋
    /// </summary>
    public bool IsPostBack { get; private set; }

    /// <summary>
    /// 顯示募集
    /// </summary>
    /// <param name="submitted">剛送出投稿後的重新導向</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面；沒有募集時 404</returns>
    public async Task<IActionResult> OnGetAsync(bool submitted, CancellationToken cancellationToken)
    {
        View = await recruitmentService.GetPublicAsync(Id, userManager.GetUserId(User), cancellationToken);
        if (View == null)
        {
            return NotFound();
        }

        if (submitted)
        {
            SubmittedCharacterName = View.MySubmissions
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => s.CharacterName)
                .FirstOrDefault();
        }

        PrepareCard();
        return Page();
    }

    /// <summary>
    /// 核心讀者投稿角色
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到這一頁；失敗時保留填寫的內容重新顯示</returns>
    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Challenge();
        }

        var result = await recruitmentService.SubmitAsync(Id, userId, FieldsVersion, CharacterName, Values, cancellationToken);
        if (!result.Succeeded)
        {
            View = await recruitmentService.GetPublicAsync(Id, userId, cancellationToken);
            if (View == null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, result.ErrorMessage);
            IsPostBack = true;
            PrepareCard();
            return Page();
        }

        StatusMessage = "已送出投稿，作者回覆後會通知你。";
        return RedirectToPage(new { id = Id, submitted = true });
    }

    /// <summary>
    /// 下載空白角色卡：開頭帶上需要的角色、世界的限制與字數上限，給 LLM 當背景。只有系列的核心讀者可以下載
    /// </summary>
    /// <param name="format">md 或 json</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>檔案；沒有募集時 404，未登入時導向登入，不是核心讀者時 403</returns>
    public async Task<IActionResult> OnGetBlankCardAsync(string format, CancellationToken cancellationToken)
    {
        var userId = userManager.GetUserId(User);
        if (userId == null)
        {
            return Challenge();
        }

        View = await recruitmentService.GetPublicAsync(Id, userId, cancellationToken);
        if (View == null)
        {
            return NotFound();
        }

        if (!View.CanUseCard)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var context = ToContext(View);
        var isJson = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase);
        var text = isJson
            ? CharacterCardFormat.RenderBlankCardJson(context, View.Fields)
            : CharacterCardFormat.RenderBlankCardMarkdown(context, View.Fields);
        return File(
            Encoding.UTF8.GetBytes(text),
            isJson ? "application/json; charset=utf-8" : "text/markdown; charset=utf-8",
            CharacterCardFormat.FileName($"角色卡-{View.NovelTitle}", isJson ? "json" : "md"));
    }

    /// <summary>
    /// 準備填寫表單的分組與空白角色卡
    /// </summary>
    private void PrepareCard()
    {
        if (View.CanSubmit)
        {
            FormGroups = CharacterCard.GroupForForm(View.Fields);
        }

        if (View.CanUseCard)
        {
            BlankCardMarkdown = CharacterCardFormat.RenderBlankCardMarkdown(ToContext(View), View.Fields);
        }
    }

    /// <summary>
    /// 表單一個欄位的顯示資料：送出失敗時帶回填寫的內容
    /// </summary>
    /// <param name="item">欄位與它在角色卡的位置</param>
    /// <returns>欄位與內容</returns>
    public RecruitmentFieldInput FieldInput(CharacterCardFormField item)
    {
        // 格式變動後同一個位置可能是另一個欄位，改用分組＋欄位名稱找；對不上的由頁面的暫存提醒投稿人
        var index = IsLayoutChanged ? ParseLayout(FieldLayout).IndexOf(ToKey(item.Field)) : item.Index;
        return new(item, index >= 0 && index < Values.Count ? Values[index] : null);
    }

    /// <summary>
    /// 欄位順序的表單值：每個欄位的鍵，順序和欄位相同
    /// </summary>
    /// <param name="fields">角色卡欄位</param>
    /// <returns>JSON</returns>
    public static string ToLayout(IReadOnlyList<CharacterField> fields) => JsonSerializer.Serialize(fields.Select(ToKey));

    /// <summary>
    /// 解析 <see cref="ToLayout"/> 的表單值
    /// </summary>
    /// <param name="layout">JSON；可以是 null 或被竄改的內容</param>
    /// <returns>每個欄位的鍵；無法解析時為空清單</returns>
    private static List<string> ParseLayout(string layout)
    {
        try
        {
            return string.IsNullOrEmpty(layout) ? [] : JsonSerializer.Deserialize<List<string>>(layout) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 欄位的鍵：分組＋欄位名稱，和 recruitment-card.js 的暫存相同
    /// </summary>
    /// <param name="field">角色卡欄位</param>
    /// <returns>鍵</returns>
    private static string ToKey(CharacterField field) => $"{field.Group}\u0001{field.Label}";

    /// <summary>
    /// 空白角色卡開頭的募集說明
    /// </summary>
    /// <param name="view">募集頁資料</param>
    /// <returns>募集說明</returns>
    private static CharacterCardContext ToContext(RecruitmentPublicView view)
        => new(view.SeriesTitle, view.NovelTitle, view.Needs, view.Constraints);
}

/// <summary>
/// 角色募集頁填寫表單的一個欄位（_RecruitmentCardFieldPartial 的 model）
/// </summary>
/// <param name="Item">欄位與它在角色卡的位置</param>
/// <param name="Value">送出失敗時保留的內容；一般顯示時為 null</param>
public sealed record RecruitmentFieldInput(CharacterCardFormField Item, string Value);