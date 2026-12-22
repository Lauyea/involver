using System.ComponentModel.DataAnnotations;

using Involver.Helpers;

namespace Involver.Models.ViewModels.Api
{
    /// <summary>
    /// 建立評論的 API 請求內容
    /// </summary>
    public class CreateCommentDto
    {
        /// <summary>
        /// 評論內容（CKEditor 的 HTML）
        /// </summary>
        public string Content { get; set; }

        /// <summary>
        /// 評論所在的頁面類型：articles、novels、episodes
        /// </summary>
        public string From { get; set; }

        /// <summary>
        /// 評論所在頁面的 ID
        /// </summary>
        public int FromID { get; set; }

        /// <summary>
        /// 介面擲骰的顆數，0 表示不擲；只在章節留言區有效
        /// </summary>
        [Range(0, DiceHelper.MaxUiRollTimes)]
        public int RollTimes { get; set; }

        /// <summary>
        /// 介面擲骰的骰子面數，0 表示不擲
        /// </summary>
        [Range(0, DiceHelper.MaxUiDiceSides)]
        public int DiceSides { get; set; }

        /// <summary>
        /// 內容是簡單輸入框送出的純文字（Issue #403）；伺服器轉成 HTML 段落後再照一般流程消毒與擲骰
        /// </summary>
        public bool IsPlainText { get; set; }

        /// <summary>
        /// 開放安價的截止時間（Issue #403）；null 表示不開放。只有作品作者在章節留言區可以用
        /// </summary>
        public DateTime? AnkaDeadline { get; set; }
    }
}
