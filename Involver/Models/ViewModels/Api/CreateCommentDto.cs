using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

using Involver.Helpers;

namespace Involver.Models.ViewModels.Api
{
    /// <summary>
    /// 建立評論的 API 請求內容
    /// </summary>
    public class CreateCommentDto : IValidatableObject
    {
        /// <summary>
        /// 評論的 HTML 超過 <see cref="Parameters.CommentHtmlLength"/> 時給使用者看的說明，新增與編輯共用
        /// </summary>
        public const string ContentTooLongMessage = "評論太長了（粗體、顏色、表格等格式也會占長度），請縮短內容或減少格式後再送出。";

        /// <summary>
        /// 評論內容：CKEditor 的 HTML，或簡單輸入框的純文字（見 <see cref="IsPlainText"/>）
        /// </summary>
        [StringLength(Parameters.CommentHtmlLength, ErrorMessage = ContentTooLongMessage)]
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

        /// <summary>
        /// 純文字沒有標籤，上限和簡單輸入框的 maxlength 相同
        /// </summary>
        /// <param name="validationContext">驗證的內容</param>
        /// <returns>純文字超過上限時的錯誤</returns>
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (IsPlainText && Content?.Length > Parameters.CommentLength)
            {
                yield return new ValidationResult($"評論最多 {Parameters.CommentLength} 個字，請縮短後再送出。", [nameof(Content)]);
            }
        }
    }
}
