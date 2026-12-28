using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace Involver.Models.ViewModels.Api
{
    /// <summary>
    /// 編輯評論的 API 請求內容
    /// </summary>
    public class UpdateCommentDto
    {
        /// <summary>
        /// 新的評論內容（CKEditor 的 HTML）
        /// </summary>
        [StringLength(Parameters.CommentHtmlLength, ErrorMessage = CreateCommentDto.ContentTooLongMessage)]
        public string Content { get; set; }
    }
}
