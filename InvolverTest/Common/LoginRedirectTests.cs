using Involver.Common;

using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Common
{
    /// <summary>
    /// 導到登入頁時帶上原本的頁面
    /// </summary>
    [TestFixture]
    public class LoginRedirectTests
    {
        [TestCase("/Feed/Bookshelf", "", "%2FFeed%2FBookshelf")]
        [TestCase("/Novels/Edit", "?id=5&tab=a%20b", "%2FNovels%2FEdit%3Fid%3D5%26tab%3Da%2520b")]
        [TestCase("/Novels/Details", "?id=5&handler=Follow", "%2FNovels%2FDetails%3Fid%3D5")]
        [TestCase("/Novels/Details", "?Handler=Follow", "%2FNovels%2FDetails")]
        public void GetLoginUrl_ForPage_KeepsPageWithoutHandler(string path, string query, string expected)
        {
            var request = new DefaultHttpContext().Request;
            request.Path = path;
            request.QueryString = new QueryString(query);

            Assert.That(LoginRedirect.GetLoginUrl(request), Is.EqualTo($"/Identity/Account/Login?returnUrl={expected}"));
        }
    }
}
