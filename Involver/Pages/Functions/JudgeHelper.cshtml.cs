using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Functions
{
    /// <summary>
    /// 判定助手：安科、安價作者在發布前計算判定機率、產生結果表、模擬戰鬥。
    /// 判定機率與結果表由 <c>/api/v1/judge</c> 計算（JudgeApiController）；對戰模擬在使用者的瀏覽器執行（wwwroot/js/tools/judge-engine.js），不佔用伺服器。
    /// 輸入只存在使用者的瀏覽器（localStorage）或匯出的 JSON 檔，不寫入資料庫。
    /// </summary>
    [AllowAnonymous]
    public class JudgeHelperModel : PageModel
    {
        /// <summary>
        /// 顯示判定助手
        /// </summary>
        public void OnGet()
        {
        }
    }
}
