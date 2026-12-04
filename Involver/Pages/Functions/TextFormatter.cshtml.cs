using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Functions
{
    /// <summary>
    /// 排版整理與字數統計：整理中文標點、引號、中英文間距、空行與段首縮排，並計算字數。
    /// 文字完全在瀏覽器端處理，草稿只存在使用者的瀏覽器（localStorage），不會傳到伺服器。
    /// </summary>
    [AllowAnonymous]
    public class TextFormatterModel : PageModel
    {
        /// <summary>
        /// 顯示排版整理器頁面。
        /// </summary>
        public void OnGet()
        {
        }
    }
}
