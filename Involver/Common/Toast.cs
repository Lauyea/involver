namespace Involver.Common
{
    /// <summary>
    /// 成就解鎖通知
    /// </summary>
    public class Toast
    {
        /// <summary>
        /// 標題（成就名稱）
        /// </summary>
        public string Header { get; set; }

        /// <summary>
        /// 內容（成就說明）
        /// </summary>
        public string Body { get; set; }

        /// <summary>
        /// 發放的虛擬 In 幣
        /// </summary>
        public decimal Award { get; set; }

        /// <summary>
        /// 等級（小寫：bronze、silver、gold、platinum），決定通知上的顏色
        /// </summary>
        public string Tier { get; set; }

        /// <summary>
        /// Font Awesome 圖示名稱，例如 <c>fa-feather</c>
        /// </summary>
        public string Icon { get; set; }
    }
}
