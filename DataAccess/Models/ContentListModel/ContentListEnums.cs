using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.ContentListModel
{
    /// <summary>
    /// 清單的種類（Issue #286）
    /// </summary>
    public enum ContentListKind
    {
        /// <summary>
        /// 稍後觀看：每個會員一個，第一次使用時由系統建立，固定私人，不能改名稱或刪除
        /// </summary>
        [Display(Name = "稍後觀看")]
        WatchLater = 0,

        /// <summary>
        /// 會員自己建立的清單
        /// </summary>
        [Display(Name = "自訂清單")]
        Custom = 1,
    }

    /// <summary>
    /// 清單的公開設定（Issue #286）
    /// </summary>
    public enum ContentListVisibility
    {
        /// <summary>
        /// 只有擁有者看得到
        /// </summary>
        [Display(Name = "私人")]
        Private = 0,

        /// <summary>
        /// 所有人都看得到，會列在擁有者個人頁的「清單」分頁
        /// </summary>
        [Display(Name = "公開")]
        Public = 1,
    }
}
