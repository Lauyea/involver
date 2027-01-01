using DataAccess.Models.ArticleModel;

using Involver.Authorization.Article;

using Microsoft.AspNetCore.Authorization;

using NUnit.Framework;

namespace InvolverTest.Authorization
{
    /// <summary>
    /// 文章的管理者
    /// </summary>
    [TestFixture]
    public class ArticleManagerAuthorizationHandlerTests : ManagerAuthorizationHandlerTestsBase<Article>
    {
        protected override string ManagerRole => "ArticleManagers";

        protected override IAuthorizationHandler CreateHandler() => new ArticleManagerAuthorizationHandler();

        protected override Article CreateResource(string ownerId) => new Article { Title = "標題", Content = "內容", ProfileID = ownerId };
    }

    /// <summary>
    /// 文章的管理員
    /// </summary>
    [TestFixture]
    public class ArticleAdministratorsAuthorizationHandlerTests : AdministratorsAuthorizationHandlerTestsBase<Article>
    {
        protected override string AdministratorsRole => "ArticleAdministrators";

        protected override IAuthorizationHandler CreateHandler() => new ArticleAdministratorsAuthorizationHandler();

        protected override Article CreateResource(string ownerId) => new Article { Title = "標題", Content = "內容", ProfileID = ownerId };
    }
}
