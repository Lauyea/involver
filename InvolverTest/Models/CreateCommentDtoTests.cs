using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

using Involver.Models.ViewModels.Api;

using NUnit.Framework;

namespace InvolverTest.Models
{
    /// <summary>
    /// 新增與編輯評論的請求內容的長度驗證；<c>[ApiController]</c> 會在執行 action 之前檢查，沒通過就回 400
    /// </summary>
    [TestFixture]
    public class CreateCommentDtoTests
    {
        [Test]
        public void Validate_WithHtmlAtLimit_Passes()
        {
            var dto = new CreateCommentDto { Content = new string('字', Parameters.CommentHtmlLength) };

            Assert.That(GetErrors(dto), Is.Empty);
        }

        [Test]
        public void Validate_WithHtmlOverLimit_ReturnsContentError()
        {
            var dto = new CreateCommentDto { Content = new string('字', Parameters.CommentHtmlLength + 1) };

            var errors = GetErrors(dto);

            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].MemberNames, Is.EqualTo(new[] { nameof(CreateCommentDto.Content) }));
            Assert.That(errors[0].ErrorMessage, Is.EqualTo(CreateCommentDto.ContentTooLongMessage));
        }

        [Test]
        public void Validate_WithPlainTextAtLimit_Passes()
        {
            var dto = new CreateCommentDto { Content = new string('字', Parameters.CommentLength), IsPlainText = true };

            Assert.That(GetErrors(dto), Is.Empty);
        }

        [Test]
        public void Validate_WithPlainTextOverLimit_ReturnsContentError()
        {
            var dto = new CreateCommentDto { Content = new string('字', Parameters.CommentLength + 1), IsPlainText = true };

            var errors = GetErrors(dto);

            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].MemberNames, Is.EqualTo(new[] { nameof(CreateCommentDto.Content) }));
            Assert.That(errors[0].ErrorMessage, Does.Contain(Parameters.CommentLength.ToString()));
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        public void Validate_WithUpdateAroundLimit_ReturnsErrorOnlyOverLimit(int extraLength, int expectedErrors)
        {
            var dto = new UpdateCommentDto { Content = new string('字', Parameters.CommentHtmlLength + extraLength) };

            Assert.That(GetErrors(dto), Has.Count.EqualTo(expectedErrors));
        }

        /// <summary>
        /// 依驗證屬性與 <see cref="IValidatableObject"/> 檢查請求內容
        /// </summary>
        /// <param name="dto">請求內容</param>
        /// <returns>驗證錯誤；通過時是空的</returns>
        private static List<ValidationResult> GetErrors(object dto)
        {
            var errors = new List<ValidationResult>();
            Validator.TryValidateObject(dto, new ValidationContext(dto), errors, validateAllProperties: true);
            return errors;
        }
    }
}
