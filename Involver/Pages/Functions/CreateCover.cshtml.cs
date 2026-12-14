using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Functions
{
    /// <summary>
    /// 製作小說封面：在背景圖上加系列名、主標題與副標題，輸出 PNG。
    /// 封面完全在使用者的瀏覽器用 Canvas 產生（wwwroot/js/tools/create-cover.js），背景圖不上傳，不佔用伺服器。
    /// </summary>
    [AllowAnonymous]
    public class CreateCoverModel : PageModel
    {
        /// <summary>
        /// 顯示製作封面頁面。
        /// </summary>
        public void OnGet()
        {
        }
    }
}
