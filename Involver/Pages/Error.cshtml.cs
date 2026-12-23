using System.Diagnostics;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages
{
    /// <summary>
    /// 未處理例外的錯誤頁，由 <c>UseExceptionHandler("/Error")</c> 用原本的 HTTP 方法重新執行。
    /// </summary>
    /// <remarks>
    /// 全站預設要登入，這一頁必須加 <see cref="AllowAnonymousAttribute"/>：否則未登入者出錯時會被轉到登入頁，
    /// 500 也會變成 302，5xx 警示算不到。表單送出（POST）出錯時同樣會執行這一頁，不能再驗證一次 anti-forgery token，
    /// 否則 500 會變成 400。
    /// </remarks>
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public class ErrorModel : PageModel
    {
        /// <summary>
        /// 這次請求的 TraceId，回報問題時用來查記錄（和重要事件的 TraceId、Application Insights 的 operation_Id 相同）
        /// </summary>
        public string TraceId => Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier;
    }
}
