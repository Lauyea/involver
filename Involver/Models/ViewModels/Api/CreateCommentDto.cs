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
    }
}
