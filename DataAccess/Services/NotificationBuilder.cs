using System.Net;

using DataAccess.Common;
using DataAccess.Models;

namespace DataAccess.Services
{
    /// <summary>
    /// 建立排程與共用 service 發出的站內通知（網站端的通知由 <c>NotificationSetter</c> 建立，格式相同）：
    /// 標題以 HTML 顯示，使用者輸入的文字要先編碼；摘要是純文字，不超過資料庫欄位長度
    /// </summary>
    internal static class NotificationBuilder
    {
        /// <summary>
        /// 建立一筆未讀通知
        /// </summary>
        /// <param name="profileId">收件人</param>
        /// <param name="type">通知種類</param>
        /// <param name="title">通知文字（已編碼）</param>
        /// <param name="excerpt">摘要（純文字）</param>
        /// <param name="url">站內網址</param>
        /// <param name="actorId">觸發者；系統通知為 null</param>
        /// <param name="createdLocal">建立時間（伺服器時間，和其他通知一致）</param>
        /// <returns>通知</returns>
        public static Notification Create(string profileId, NotificationType type, string title, string? excerpt, string url, string? actorId, DateTime createdLocal) => new()
        {
            ProfileID = profileId,
            Type = type,
            Title = title,
            Excerpt = string.IsNullOrEmpty(excerpt) ? null : Truncate(excerpt),
            Url = url,
            ActorID = actorId,
            CreatedDate = createdLocal,
            IsRead = false,
        };

        /// <summary>
        /// 標題會以 HTML 顯示，使用者輸入的文字要先編碼
        /// </summary>
        /// <param name="text">使用者輸入的文字</param>
        /// <returns>編碼後的文字</returns>
        public static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

        /// <summary>
        /// 確保摘要不超過資料庫欄位長度
        /// </summary>
        /// <param name="text">摘要</param>
        /// <returns>截斷後的摘要</returns>
        public static string Truncate(string text)
        {
            if (text.Length <= Parameters.NotificationExcerptLength)
            {
                return text;
            }

            return string.Concat(text.AsSpan(0, Parameters.NotificationExcerptLength - 3), "...");
        }
    }
}
