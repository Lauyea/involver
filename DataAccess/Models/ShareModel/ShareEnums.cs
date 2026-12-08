using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.ShareModel
{
    /// <summary>
    /// 被分享的內容類型（Issue #298）。數值會存進資料庫，只能新增，不要修改既有的數值
    /// </summary>
    public enum ShareContentType : byte
    {
        /// <summary>創作（小說）</summary>
        [Display(Name = "創作")]
        Novel = 1,

        /// <summary>章節</summary>
        [Display(Name = "章節")]
        Episode = 2,

        /// <summary>文章（含公告與意見回饋）</summary>
        [Display(Name = "文章")]
        Article = 3,
    }

    /// <summary>
    /// 分享的方式（Issue #298）。數值會存進資料庫，只能新增，不要修改既有的數值
    /// </summary>
    public enum ShareMethod : byte
    {
        /// <summary>複製連結（或連同分享文字一起複製）</summary>
        [Display(Name = "複製連結")]
        CopyLink = 1,

        /// <summary>系統分享選單（Web Share API）</summary>
        [Display(Name = "系統分享選單")]
        WebShare = 2,
    }
}
