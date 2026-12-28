using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;

using Involver.Common;
using Involver.Pages.Functions;
using Involver.Pages.Preview;
using Involver.Services;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Pages
{
    [TestFixture]
    public class PreviewPagesTests
    {
        private SqliteConnection _connection = null!;
        private DbContextOptions<ApplicationDbContext> _options = null!;
        private PasswordHasher<Preview> _passwordHasher = null!;

        [SetUp]
        public void SetUp()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            // SQL Server 的函式，SQLite 沒有：nvarchar 每個字元 2 個位元組
            _connection.CreateFunction("DATALENGTH", (string? text) => text == null ? (long?)null : text.Length * 2L);

            _options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(_connection)
                .Options;

            using var context = new ApplicationDbContext(_options);
            context.Database.EnsureCreated();

            _passwordHasher = new PasswordHasher<Preview>();
        }

        [TearDown]
        public void TearDown()
        {
            _connection?.Dispose();
        }

        private ApplicationDbContext CreateContext() => new ApplicationDbContext(_options);

        /// <summary>
        /// 建立試閱的總量上限
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="maxTotalMegabytes">設定值；null 表示沒有設定</param>
        /// <param name="logger">記錄器</param>
        /// <returns>總量上限</returns>
        private static PreviewStorageLimit CreateStorageLimit(ApplicationDbContext context, string? maxTotalMegabytes = null, ILogger<PreviewStorageLimit>? logger = null)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [PreviewStorageLimit.MaxTotalMegabytesConfigKey] = maxTotalMegabytes })
                .Build();
            return new PreviewStorageLimit(context, configuration, logger ?? NullLogger<PreviewStorageLimit>.Instance);
        }

        /// <summary>
        /// 加入一篇佔用指定容量的試閱
        /// </summary>
        /// <param name="bytes">內容的位元組數</param>
        /// <param name="expiresAt">有效期限（UTC）</param>
        private async Task AddPreviewAsync(int bytes, DateTime expiresAt)
        {
            using var context = CreateContext();
            context.Previews.Add(new Preview
            {
                Token = Guid.NewGuid().ToString(),
                Title = "試閱",
                ContentHtml = new string('字', bytes / 2),
                PasswordHash = "hash",
                RevokePasswordHash = "hash",
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = expiresAt,
            });
            await context.SaveChangesAsync();
        }

        [TestCase(0, true)]
        [TestCase(1, false)]
        public async Task HasRoomForAsync_NearLimit_CountsNewContent(int extraCharacters, bool expected)
        {
            const int megabyte = 1024 * 1024;
            await AddPreviewAsync(megabyte - 20, DateTime.UtcNow.AddDays(1));
            using var context = CreateContext();

            var result = await CreateStorageLimit(context, "1").HasRoomForAsync(new string('a', 10 + extraCharacters), CancellationToken.None);

            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public async Task HasRoomForAsync_WithExpiredPreviews_StillCountsThem()
        {
            await AddPreviewAsync(1024 * 1024, DateTime.UtcNow.AddDays(-1));
            using var context = CreateContext();

            Assert.That(await CreateStorageLimit(context, "1").HasRoomForAsync("a", CancellationToken.None), Is.False);
        }

        [TestCase(null)]
        [TestCase("0")]
        public async Task HasRoomForAsync_WithDefaultOrDisabledLimit_ReturnsTrue(string? maxTotalMegabytes)
        {
            await AddPreviewAsync(2 * 1024 * 1024, DateTime.UtcNow.AddDays(1));
            using var context = CreateContext();

            Assert.That(await CreateStorageLimit(context, maxTotalMegabytes).HasRoomForAsync("a", CancellationToken.None), Is.True);
        }

        [Test]
        public async Task PreviewModel_Post_WhenStorageFull_KeepsInputAndLogsEvent()
        {
            await AddPreviewAsync(1024 * 1024, DateTime.UtcNow.AddDays(1));
            using var context = CreateContext();
            var logger = Substitute.For<ILogger<PreviewStorageLimit>>();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context, "1", logger))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>小說內容</p>",
                    ReadPassword = "readPassword123",
                    RevokePassword = "revokePassword456",
                    ExpiresAt = DateTime.Now.AddDays(7)
                }
            };
            pageModel.PageContext = new PageContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new PageActionDescriptor(), new ModelStateDictionary()));

            var result = await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.IsCreated, Is.False);
            Assert.That(pageModel.ModelState[string.Empty]!.Errors.Single().ErrorMessage, Does.Contain("空間已滿"));
            Assert.That(await context.Previews.CountAsync(), Is.EqualTo(1));
            logger.Received(1).Log(LogLevel.Warning, LogEventIds.PreviewStorageFull, Arg.Any<object>(), null, Arg.Any<Func<object, Exception?, string>>());
        }

        [Test]
        public async Task PreviewModel_Post_SamePasswords_AddsModelError()
        {
            using var context = CreateContext();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>小說內容</p>",
                    ReadPassword = "samePassword123",
                    RevokePassword = "samePassword123",
                    ExpiresAt = DateTime.Now.AddDays(7)
                }
            };

            var httpContext = new DefaultHttpContext();
            var modelState = new ModelStateDictionary();
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), modelState);
            pageModel.PageContext = new PageContext(actionContext);

            var result = await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.ModelState.ContainsKey("Input.RevokePassword"), Is.True);
        }

        [Test]
        public async Task PreviewModel_Post_PastExpiry_AddsModelError()
        {
            using var context = CreateContext();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>小說內容</p>",
                    ReadPassword = "readPassword123",
                    RevokePassword = "revokePassword456",
                    ExpiresAt = DateTime.Now.AddDays(-1)
                }
            };

            var httpContext = new DefaultHttpContext();
            var modelState = new ModelStateDictionary();
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), modelState);
            pageModel.PageContext = new PageContext(actionContext);

            var result = await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.ModelState.ContainsKey("Input.ExpiresAt"), Is.True);
        }

        [TestCase(Parameters.PreviewMaxDays, false)]
        [TestCase(Parameters.PreviewMaxDays + 1, true)]
        public async Task PreviewModel_Post_WithLongExpiry_RejectsOnlyOverLimit(int days, bool hasError)
        {
            using var context = CreateContext();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>小說內容</p>",
                    ReadPassword = "readPassword123",
                    RevokePassword = "revokePassword456",
                    ExpiresAt = DateTime.Now.AddDays(days)
                }
            };
            pageModel.PageContext = new PageContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new PageActionDescriptor(), new ModelStateDictionary()));

            await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(pageModel.ModelState.ContainsKey("Input.ExpiresAt"), Is.EqualTo(hasError));
            Assert.That(await context.Previews.CountAsync(), Is.EqualTo(hasError ? 0 : 1));
        }

        [Test]
        public async Task PreviewModel_Post_WhenContentTooComplex_AddsModelErrorWithoutSaving()
        {
            using var context = CreateContext();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>" + string.Concat(Enumerable.Range(0, 400).Select(i => $"<b id={i}>")) + string.Concat(Enumerable.Repeat("<p>x", 1_000)),
                    ReadPassword = "readPassword123",
                    RevokePassword = "revokePassword456",
                    ExpiresAt = DateTime.Now.AddDays(7)
                }
            };
            pageModel.PageContext = new PageContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new PageActionDescriptor(), new ModelStateDictionary()));

            var result = await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.ModelState.ContainsKey("Input.ContentHtml"), Is.True);
            Assert.That(await context.Previews.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task PreviewModel_Post_ValidInput_CreatesPreviewWithSecureTokenAndHashedPasswords()
        {
            using var context = CreateContext();
            var pageModel = new PreviewModel(context, _passwordHasher, CreateStorageLimit(context))
            {
                Input = new PreviewModel.InputModel
                {
                    Title = "測試小說",
                    ContentHtml = "<p>小說內容</p>",
                    ReadPassword = "readPassword123",
                    RevokePassword = "revokePassword456",
                    ExpiresAt = DateTime.Now.AddDays(7)
                }
            };

            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("involver.tw");
            var modelState = new ModelStateDictionary();
            var actionContext = new ActionContext(httpContext, new RouteData(), new PageActionDescriptor(), modelState);
            pageModel.PageContext = new PageContext(actionContext);

            var result = await pageModel.OnPostAsync(CancellationToken.None);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.IsCreated, Is.True);
            Assert.That(pageModel.PreviewUrl, Does.StartWith("https://involver.tw/Preview/"));

            // Verify saved in DB
            using var verifyContext = CreateContext();
            var saved = await verifyContext.Previews.FirstOrDefaultAsync();
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Token, Is.Not.Empty);
            Assert.That(saved.Title, Is.EqualTo("測試小說"));
            Assert.That(saved.PasswordHash, Is.Not.EqualTo("readPassword123")); // Must not be cleartext
            Assert.That(saved.RevokePasswordHash, Is.Not.EqualTo("revokePassword456")); // Must not be cleartext

            // Verify hashes are valid
            var readVerify = _passwordHasher.VerifyHashedPassword(saved, saved.PasswordHash, "readPassword123");
            Assert.That(readVerify, Is.EqualTo(PasswordVerificationResult.Success));

            var revokeVerify = _passwordHasher.VerifyHashedPassword(saved, saved.RevokePasswordHash, "revokePassword456");
            Assert.That(revokeVerify, Is.EqualTo(PasswordVerificationResult.Success));
        }

        [Test]
        public async Task PreviewIndexModel_Get_EmptyToken_RedirectsToFunctions()
        {
            using var context = CreateContext();
            var pageModel = new Involver.Pages.Preview.IndexModel(context);

            var result = await pageModel.OnGetAsync(string.Empty);

            Assert.That(result, Is.InstanceOf<RedirectToPageResult>());
            var redirectResult = (RedirectToPageResult)result;
            Assert.That(redirectResult.PageName, Is.EqualTo("/Functions/Preview"));
        }

        [Test]
        public async Task PreviewIndexModel_Get_TokenNotFound_ReturnsNotFound()
        {
            using var context = CreateContext();
            var pageModel = new Involver.Pages.Preview.IndexModel(context);

            var result = await pageModel.OnGetAsync("non-existent-token");

            Assert.That(result, Is.InstanceOf<NotFoundResult>());
        }

        [Test]
        public async Task PreviewIndexModel_Get_ValidToken_SetsPropertiesCorrectly()
        {
            using var context = CreateContext();
            var preview = new Preview
            {
                Token = "valid-token-789",
                Title = "測試標題",
                ContentHtml = "<p>內文</p>",
                PasswordHash = "hash1",
                RevokePasswordHash = "hash2",
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(3),
                RevokedAt = null
            };
            context.Previews.Add(preview);
            await context.SaveChangesAsync();

            var pageModel = new Involver.Pages.Preview.IndexModel(context);
            var result = await pageModel.OnGetAsync(preview.Token);

            Assert.That(result, Is.InstanceOf<PageResult>());
            Assert.That(pageModel.Token, Is.EqualTo("valid-token-789"));
            Assert.That(pageModel.IsExpired, Is.False);
            Assert.That(pageModel.IsRevoked, Is.False);
        }
    }
}
