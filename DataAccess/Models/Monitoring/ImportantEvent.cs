using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.Logging;

namespace DataAccess.Models.Monitoring
{
    /// <summary>
    /// Issue #259：重要事件（Error 以上的 Log、指定 EventId 的業務事件），給管理員後台查詢與標記處理。
    /// 相同指紋只存一筆，再次發生時累加次數並更新最後一次的內容。
    /// 完整的 Log 仍在 Application Insights，用 <see cref="TraceId"/> 對應。
    /// </summary>
    public class ImportantEvent
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public long Id { get; set; }

        /// <summary>
        /// 指紋：EventId、發生位置、例外類型（與少數事件的額外資訊）組成的 SHA-256 十六進位字串
        /// </summary>
        [Required]
        [StringLength(64)]
        public required string Fingerprint { get; set; }

        /// <summary>
        /// 分類
        /// </summary>
        public ImportantEventCategory Category { get; set; }

        /// <summary>
        /// 等級（最後一次發生時的等級）
        /// </summary>
        public LogLevel Level { get; set; }

        /// <summary>
        /// Log 的 EventId；沒有指定時是 0
        /// </summary>
        public int EventId { get; set; }

        /// <summary>
        /// Log 的 EventId 名稱
        /// </summary>
        [StringLength(128)]
        public string? EventName { get; set; }

        /// <summary>
        /// 發生位置（logger category），例如 <c>Involver.Services.Email.EmailSender</c>
        /// </summary>
        [Required]
        [StringLength(256)]
        public required string Source { get; set; }

        /// <summary>
        /// 最後一次的訊息
        /// </summary>
        [Required]
        [StringLength(ImportantEventLimits.MessageLength)]
        public required string Message { get; set; }

        /// <summary>
        /// 例外類型（完整名稱）；沒有例外時為 null
        /// </summary>
        [StringLength(256)]
        public string? ExceptionType { get; set; }

        /// <summary>
        /// 最後一次的例外內容（含堆疊），過長時截斷
        /// </summary>
        [StringLength(ImportantEventLimits.ExceptionDetailLength)]
        public string? ExceptionDetail { get; set; }

        /// <summary>
        /// 發生次數
        /// </summary>
        public int OccurrenceCount { get; set; }

        /// <summary>
        /// 第一次發生時間（UTC）
        /// </summary>
        public DateTime FirstOccurredAt { get; set; }

        /// <summary>
        /// 最後一次發生時間（UTC）
        /// </summary>
        public DateTime LastOccurredAt { get; set; }

        /// <summary>
        /// 最後一次的 TraceId，等於 Application Insights 的 operation_Id
        /// </summary>
        [StringLength(32)]
        public string? TraceId { get; set; }

        /// <summary>
        /// 最後一次的使用者 Id（AspNetUsers.Id）；未登入或排程時為 null
        /// </summary>
        [StringLength(450)]
        public string? UserId { get; set; }

        /// <summary>
        /// 最後一次的 request 路徑（不含查詢字串）
        /// </summary>
        [StringLength(ImportantEventLimits.RequestPathLength)]
        public string? RequestPath { get; set; }

        /// <summary>
        /// 處理狀態
        /// </summary>
        public ImportantEventStatus Status { get; set; } = ImportantEventStatus.Open;

        /// <summary>
        /// 處理人的 ProfileID
        /// </summary>
        [StringLength(450)]
        public string? HandledByProfileId { get; set; }

        /// <summary>
        /// 處理人當下的用戶名
        /// </summary>
        [StringLength(256)]
        public string? HandledByUserName { get; set; }

        /// <summary>
        /// 處理時間（UTC）
        /// </summary>
        public DateTime? HandledAt { get; set; }
    }

    /// <summary>
    /// 重要事件欄位的長度上限
    /// </summary>
    public static class ImportantEventLimits
    {
        /// <summary>
        /// 訊息長度上限
        /// </summary>
        public const int MessageLength = 2000;

        /// <summary>
        /// 例外內容長度上限
        /// </summary>
        public const int ExceptionDetailLength = 8000;

        /// <summary>
        /// Request 路徑長度上限
        /// </summary>
        public const int RequestPathLength = 512;
    }

    /// <summary>
    /// 重要事件的分類。數值會存進資料庫，只能新增，不要修改既有的數值
    /// </summary>
    public enum ImportantEventCategory : byte
    {
        /// <summary>其他</summary>
        [Display(Name = "其他")]
        Other = 0,

        /// <summary>寄信（EventId 1000～1099）</summary>
        [Display(Name = "寄信")]
        Email = 1,

        /// <summary>排程工作（EventId 1100～1199）</summary>
        [Display(Name = "排程工作")]
        RoutineWork = 2,

        /// <summary>安全性（EventId 1200～1299）</summary>
        [Display(Name = "安全性")]
        Security = 3,

        /// <summary>資料庫（EventId 1300～1399，或資料庫的例外）</summary>
        [Display(Name = "資料庫")]
        Database = 4,

        /// <summary>金流（EventId 1400～1499）</summary>
        [Display(Name = "金流")]
        Payment = 5,

        /// <summary>站內連結壞掉（EventId 1500～1599）</summary>
        [Display(Name = "站內連結")]
        BrokenLink = 6,

        /// <summary>未處理的例外</summary>
        [Display(Name = "未處理例外")]
        UnhandledException = 7,
    }

    /// <summary>
    /// 重要事件的處理狀態。數值會存進資料庫，只能新增，不要修改既有的數值
    /// </summary>
    public enum ImportantEventStatus : byte
    {
        /// <summary>未處理</summary>
        [Display(Name = "未處理")]
        Open = 0,

        /// <summary>已確認：問題已處理。再次發生時會回到未處理</summary>
        [Display(Name = "已確認")]
        Acknowledged = 1,

        /// <summary>已忽略：不需要處理。再次發生時維持已忽略，只累加次數</summary>
        [Display(Name = "已忽略")]
        Ignored = 2,
    }
}
