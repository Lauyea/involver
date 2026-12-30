using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages
{
    /// <summary>
    /// 網址沒有對應頁面時的 404 頁，由 <see cref="Common.NotFoundPageExtensions.UseNotFoundPage"/> 重新執行。
    /// </summary>
    /// <remarks>
    /// 全站預設要登入，這一頁必須加 <see cref="AllowAnonymousAttribute"/>，否則未登入者打錯網址會被轉到登入頁。
    /// </remarks>
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public class NotFoundModel : PageModel
    {
        /// <summary>
        /// 顯示 404 頁。直接打開 /NotFound 也回 404，不讓搜尋引擎當成一般頁面
        /// </summary>
        /// <returns>404 頁；重新執行的原因是其他錯誤（例如 400）時沒有內容，維持原本的狀態碼</returns>
        public IActionResult OnGet()
        {
            var isReExecuted = HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is not null;
            if (isReExecuted && Response.StatusCode != StatusCodes.Status404NotFound)
            {
                return new EmptyResult();
            }

            Response.StatusCode = StatusCodes.Status404NotFound;
            return Page();
        }
    }
}
