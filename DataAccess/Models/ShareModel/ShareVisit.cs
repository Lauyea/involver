using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.ShareModel
{
    /// <summary>
    /// 從分享連結（<c>?ref=share</c>）進來的讀者（Issue #298）。
    /// 同一個訪客對同一份內容只記一筆（<see cref="VisitorHash"/>＋內容的唯一索引），重新整理或重複點連結都不會多算
    /// </summary>
    public class ShareVisit
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int ShareVisitId { get; set; }

        /// <summary>
        /// 進來看的內容類型
        /// </summary>
        public ShareContentType ContentType { get; set; }

        /// <summary>
        /// 進來看的內容 ID（依 <see cref="ContentType"/> 是小說、章節或文章的 ID）。內容都是軟刪除，所以不設外鍵
        /// </summary>
        public int ContentId { get; set; }

        /// <summary>
        /// 連結指向章節裡的哪一場投票（網址的 <c>#voting-{id}</c>）；沒有時為 null
        /// </summary>
        public int? VotingId { get; set; }

        /// <summary>
        /// 訪客的雜湊（十六進位小寫）：會員用會員 ID，未登入用來源 IP（IPv6 取前 64 位元）。只用來去除重複。
        /// 正式環境用設定的金鑰算 HMAC-SHA256，沒有金鑰就無法反推；沒設定金鑰時是 SHA-256，可以用窮舉反推
        /// </summary>
        [Required]
        [MaxLength(64)]
        public required string VisitorHash { get; set; }

        /// <summary>
        /// 進來時是否已登入；未登入的是分享帶進的新讀者
        /// </summary>
        public bool IsMember { get; set; }

        /// <summary>
        /// 進來的時間（UTC）
        /// </summary>
        public DateTime VisitedAt { get; set; }
    }
}
