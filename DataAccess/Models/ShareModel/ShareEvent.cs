namespace DataAccess.Models.ShareModel
{
    /// <summary>
    /// 一次分享（Issue #298）：讀者按下分享，複製了連結或開啟系統分享選單。
    /// 不記錄分享者是誰，分享連結也不帶分享者的代碼；第一版分享不給獎勵（每週任務「分享」照舊完成）
    /// </summary>
    public class ShareEvent
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int ShareEventId { get; set; }

        /// <summary>
        /// 分享的內容類型
        /// </summary>
        public ShareContentType ContentType { get; set; }

        /// <summary>
        /// 分享的內容 ID（依 <see cref="ContentType"/> 是小說、章節或文章的 ID）。內容都是軟刪除，所以不設外鍵
        /// </summary>
        public int ContentId { get; set; }

        /// <summary>
        /// 分享的是章節裡的哪一場投票；分享整個內容時為 null
        /// </summary>
        public int? VotingId { get; set; }

        /// <summary>
        /// 分享的方式
        /// </summary>
        public ShareMethod Method { get; set; }

        /// <summary>
        /// 分享時是否已登入
        /// </summary>
        public bool IsMember { get; set; }

        /// <summary>
        /// 分享的時間（UTC）
        /// </summary>
        public DateTime SharedAt { get; set; }
    }
}
