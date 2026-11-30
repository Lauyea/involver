using Involver.Models.ViewModels.Emails;

using NUnit.Framework;

namespace InvolverTest.Services
{
    [TestFixture]
    public class ActionEmailViewModelTests
    {
        [Test]
        public void ToPlainText_WithActionEmail_ContainsLinkWithoutHtml()
        {
            var model = new ActionEmailViewModel
            {
                Preheader = "預覽",
                Title = "驗證你的電子郵件",
                Greeting = "newbie 你好：",
                Paragraphs = ["請點下面的按鈕完成驗證。"],
                ButtonText = "驗證電子郵件",
                ActionUrl = "https://involver.tw/Identity/Account/ConfirmEmail?userId=1&code=abc",
                Notes = ["這個連結在 24 小時內有效。"],
                SiteUrl = "https://involver.tw/",
                SupportEmail = "service@involver.tw",
            };

            var text = model.ToPlainText();

            Assert.That(text, Does.StartWith("newbie 你好："));
            Assert.That(text, Does.Contain("驗證電子郵件：").And.Contain(model.ActionUrl));
            Assert.That(text, Does.Contain("這個連結在 24 小時內有效。").And.Contain("service@involver.tw"));
            Assert.That(text, Does.Not.Contain("<").And.Not.Contain(">"));
        }
    }
}
