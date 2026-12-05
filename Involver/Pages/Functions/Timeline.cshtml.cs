using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Pages.Functions
{
    /// <summary>
    /// 時間軸檢視器：開啟作者依格式寫好的時間軸 Markdown，顯示人物表、勢力表、鳥瞰、列表與檢查結果，並可匯出單一 HTML。
    /// 檔案只在瀏覽器端解析（timeline-core.js），不上傳、不寫入資料庫。
    /// </summary>
    [AllowAnonymous]
    public class TimelineModel : PageModel
    {
        /// <summary>
        /// 範例時間軸檔（虛構的世界）。
        /// </summary>
        public string SampleUrl { get; } = "~/files/timeline/timeline-sample.md";

        /// <summary>
        /// 給 AI 與作者看的格式說明。
        /// </summary>
        public string FormatUrl { get; } = "~/files/timeline/timeline-format.md";

        /// <summary>
        /// 顯示時間軸檢視器頁面。
        /// </summary>
        public void OnGet()
        {
        }
    }
}
