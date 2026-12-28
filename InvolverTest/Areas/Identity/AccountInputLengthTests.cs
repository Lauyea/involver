using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;

using DataAccess.Common;

using Involver.Areas.Identity.Pages.Account;
using Involver.Areas.Identity.Pages.Account.Manage;

using Microsoft.AspNetCore.Mvc;

using NUnit.Framework;

namespace InvolverTest.Areas.Identity
{
    /// <summary>
    /// 帳號頁面的輸入欄位都要有長度上限，而且不能擋掉現有的帳號
    /// </summary>
    [TestFixture]
    public class AccountInputLengthTests
    {
        /// <summary>
        /// Identity 頁面裡所有用戶名、密碼與 Email 的輸入欄位；新增頁面時會自動納入
        /// </summary>
        private static IEnumerable<TestCaseData> AccountInputs() => typeof(LoginModel).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Involver.Areas.Identity.Pages.Account", StringComparison.Ordinal) == true)
            .SelectMany(t => t.GetProperties())
            .Where(p => p.GetCustomAttribute<BindPropertyAttribute>() != null)
            .SelectMany(p => p.PropertyType.GetProperties())
            .Where(p => p.PropertyType == typeof(string)
                && (p.Name.Contains("UserName", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Password") || p.Name.Contains("Email")))
            .Select(p => new TestCaseData(p).SetArgDisplayNames($"{p.DeclaringType!.DeclaringType!.Name}.{p.Name}"));

        [Test]
        public void AccountInputs_WhenListed_IncludesKnownPages()
        {
            var pages = AccountInputs().Select(c => ((PropertyInfo)c.Arguments[0]!).DeclaringType!.DeclaringType).Distinct().ToList();

            Assert.That(pages, Is.SupersetOf(new[]
            {
                typeof(LoginModel), typeof(RegisterModel), typeof(ExternalLoginModel), typeof(ForgotPasswordModel),
                typeof(ResetPasswordModel), typeof(ResendEmailConfirmationModel), typeof(EmailModel), typeof(IndexModel),
                typeof(ChangePasswordModel), typeof(SetPasswordModel), typeof(DeletePersonalDataModel),
            }));
        }

        [TestCaseSource(nameof(AccountInputs))]
        public void InputModel_ForAccountField_HasLengthLimit(PropertyInfo property)
        {
            var limit = property.GetCustomAttribute<StringLengthAttribute>();

            Assert.That(limit, Is.Not.Null);
            Assert.That(limit!.MaximumLength, Is.LessThanOrEqualTo(Parameters.AccountLookupMaxLength));
        }

        [Test]
        public void LoginInput_AtLimit_IsValid()
        {
            var input = new LoginModel.InputModel
            {
                Username = new string('a', Parameters.AccountLookupMaxLength),
                Password = new string('p', Parameters.CurrentPasswordMaxLength),
            };

            Assert.That(Validate(input), Is.Empty);
        }

        [Test]
        public void LoginInput_OverLimit_ReturnsErrorForEachField()
        {
            var input = new LoginModel.InputModel
            {
                Username = new string('a', Parameters.AccountLookupMaxLength + 1),
                Password = new string('p', Parameters.CurrentPasswordMaxLength + 1),
            };

            Assert.That(Validate(input), Is.EquivalentTo(new[] { "用戶名 最多 256 個字元", "密碼 最多 256 個字元" }));
        }

        /// <summary>
        /// 可以設定的密碼都要能用來登入
        /// </summary>
        [Test]
        public void CurrentPasswordLimit_ComparedWithNewPassword_IsNotSmaller()
        {
            Assert.That(Parameters.CurrentPasswordMaxLength, Is.GreaterThanOrEqualTo(Parameters.PasswordMaxLength));
        }

        /// <summary>
        /// 依 DataAnnotations 驗證
        /// </summary>
        private static List<string?> Validate(object input)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true);
            return results.Select(r => r.ErrorMessage).ToList();
        }
    }
}
