using Involver.Helpers;

using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Involver.Extensions;

/// <summary>
/// <see cref="ModelStateDictionary"/> 的擴充
/// </summary>
public static class ModelStateExtensions
{
    /// <summary>內容的格式太複雜時的錯誤訊息</summary>
    public const string ContentTooComplexMessage = "內容的格式太複雜，沒辦法照原樣顯示，所以還沒有存檔。請減少巢狀的格式，或在編輯器選取內容後按「移除格式」，再送出一次。";

    /// <summary>
    /// 內容的格式太複雜、顯示時會退回純文字（見 <see cref="CustomHtmlSanitizer.IsTooComplex"/>）時加上錯誤，讓作者在存檔前知道。
    /// 已經有錯誤的欄位（例如超過長度上限）不再檢查
    /// </summary>
    /// <param name="modelState">表單的驗證狀態</param>
    /// <param name="key">內容欄位的名稱，例如 <c>Article.Content</c></param>
    /// <param name="html">作者送出的內容，可以是 null</param>
    public static void AddErrorIfTooComplex(this ModelStateDictionary modelState, string key, string html)
    {
        if (modelState.GetFieldValidationState(key) != ModelValidationState.Invalid && CustomHtmlSanitizer.IsTooComplex(html))
        {
            modelState.AddModelError(key, ContentTooComplexMessage);
        }
    }
}
