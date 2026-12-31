using System;
using System.Collections;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Controllers;

using InvolverTest.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using NUnit.Framework;

namespace InvolverTest.Controllers
{
    /// <summary>
    /// 批次觀看數（<see cref="ViewsController"/>）一次可以查詢的作品數
    /// </summary>
    [TestFixture]
    public class ViewsControllerTests
    {
        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
            using var context = _database.CreateContext();
            context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
            context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", SeqNo = 1 });
            context.Novels.Add(new Novel { NovelID = 1, Title = "小說", Introduction = "介紹", ProfileID = "author" });
            context.Views.Add(new View { NovelId = 1, CreateTime = DateTime.Now });
            context.SaveChanges();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetBatchNovelViewsAsync_AtLimit_ReturnsViews()
        {
            using var context = _database.CreateContext();

            var result = await CreateController(context).GetBatchNovelViewsAsync(Ids(ViewsController.MaxBatchIds));

            Assert.That(result, Is.TypeOf<OkObjectResult>());
            Assert.That((IDictionary)((OkObjectResult)result).Value!, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task GetBatchViewsAsync_OverLimit_ReturnsBadRequest()
        {
            using var context = _database.CreateContext();
            var controller = CreateController(context);
            var ids = Ids(ViewsController.MaxBatchIds + 1);

            Assert.That(await controller.GetBatchNovelViewsAsync(ids), Is.TypeOf<BadRequestResult>());
            Assert.That(await controller.GetBatchArticleViewsAsync(ids), Is.TypeOf<BadRequestResult>());
        }

        /// <summary>
        /// 從 1 開始的作品 ID
        /// </summary>
        private static int[] Ids(int count) => Enumerable.Range(1, count).ToArray();

        /// <summary>
        /// 建立未登入的觀看數 API
        /// </summary>
        private static ViewsController CreateController(ApplicationDbContext context) => new(context)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) } },
        };
    }
}
