using Involver.Helpers;
using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Helpers
{
    /// <summary>
    /// Issue #297：分享預覽卡的預設值、完整網址、不公開頁面的 noindex 與 canonical
    /// </summary>
    [TestFixture]
    public class PageMetaBuilderTests
    {
        private const string BaseUrl = "https://involver.tw";

        [Test]
        public void Resolve_WithoutPageMeta_UsesSiteDefaults()
        {
            var result = PageMetaBuilder.Resolve(null, "屬於每個人的創作", BaseUrl, new PathString("/"), QueryString.Empty);

            Assert.Multiple(() =>
            {
                Assert.That(result.Title, Is.EqualTo("Involver - 屬於每個人的創作"));
                Assert.That(result.Description, Is.EqualTo(PageMetaBuilder.DefaultDescription));
                Assert.That(result.ImageUrl, Is.EqualTo("https://involver.tw/images/og-default.png"));
                Assert.That(result.Type, Is.EqualTo("website"));
                Assert.That(result.Robots, Is.Null);
                Assert.That(result.CanonicalUrl, Is.EqualTo("https://involver.tw/"));
                Assert.That(result.Url, Is.EqualTo("https://involver.tw/"));
            });
        }

        [Test]
        public void Resolve_WithPageMeta_UsesPageValuesAndAbsoluteUrls()
        {
            var meta = new PageMeta
            {
                Title = "作品標題",
                Description = "作品簡介",
                ImageUrl = "/files/cover.png",
                Type = "book",
                CanonicalPath = "/Novels/Details/12",
            };

            var result = PageMetaBuilder.Resolve(meta, "作品標題", BaseUrl, new PathString("/Novels/Details/12"), new QueryString("?ref=share"));

            Assert.Multiple(() =>
            {
                Assert.That(result.Title, Is.EqualTo("作品標題"));
                Assert.That(result.Description, Is.EqualTo("作品簡介"));
                Assert.That(result.ImageUrl, Is.EqualTo("https://involver.tw/files/cover.png"));
                Assert.That(result.Type, Is.EqualTo("book"));
                Assert.That(result.CanonicalUrl, Is.EqualTo("https://involver.tw/Novels/Details/12"));
                Assert.That(result.Url, Is.EqualTo(result.CanonicalUrl));
            });
        }

        [TestCase("/Identity/Account/Manage")]
        [TestCase("/identity/account/login")]
        [TestCase("/Admin/Users")]
        [TestCase("/Creator")]
        [TestCase("/Preview/abc123")]
        [TestCase("/Novels/Edit/5")]
        [TestCase("/Episodes/Create")]
        [TestCase("/Articles/Delete")]
        public void Resolve_WhenPathIsPrivate_AddsNoIndexWithoutCanonical(string path)
        {
            var result = PageMetaBuilder.Resolve(null, "設定", BaseUrl, new PathString(path), new QueryString("?id=5"));

            Assert.Multiple(() =>
            {
                Assert.That(result.Robots, Is.EqualTo(PageMetaBuilder.PrivateRobots));
                Assert.That(result.CanonicalUrl, Is.Null);
                Assert.That(result.Url, Is.EqualTo(BaseUrl + path));
                Assert.That(result.Description, Is.EqualTo(PageMetaBuilder.DefaultDescription));
            });
        }

        [TestCase("/Novels/Details/5")]
        [TestCase("/Episodes/Details")]
        [TestCase("/Creators")]
        [TestCase("/Functions/Preview")]
        public void IsPrivatePath_WhenPathIsPublic_ReturnsFalse(string path)
        {
            Assert.That(PageMetaBuilder.IsPrivatePath(new PathString(path)), Is.False);
        }

        [Test]
        public void Resolve_WhenPageSetsRobots_UsesPageRobotsAndOmitsCanonical()
        {
            var meta = new PageMeta { Robots = "noindex, nofollow, noarchive" };

            var result = PageMetaBuilder.Resolve(meta, "試閱", BaseUrl, new PathString("/Novels/Details/5"), QueryString.Empty);

            Assert.Multiple(() =>
            {
                Assert.That(result.Robots, Is.EqualTo("noindex, nofollow, noarchive"));
                Assert.That(result.CanonicalUrl, Is.Null);
            });
        }

        [Test]
        public void Resolve_WithoutCanonicalPath_RemovesTrackingQuery()
        {
            var query = new QueryString("?id=5&ref=share&utm_source=line&pageIndex=2&fbclid=abc");

            var result = PageMetaBuilder.Resolve(null, "章節", BaseUrl, new PathString("/Episodes/Details"), query);

            Assert.That(result.CanonicalUrl, Is.EqualTo("https://involver.tw/Episodes/Details?id=5&pageIndex=2"));
        }

        [Test]
        public void RemoveTrackingQuery_WhenOnlyTrackingKeys_ReturnsEmpty()
        {
            var result = PageMetaBuilder.RemoveTrackingQuery(new QueryString("?ref=share&UTM_campaign=x"));

            Assert.That(result.HasValue, Is.False);
        }

        [TestCase("https://cdn.example.com/a.png", "https://cdn.example.com/a.png")]
        [TestCase("//cdn.example.com/a.png", "https://cdn.example.com/a.png")]
        [TestCase("/files/a.png", "https://involver.tw/files/a.png")]
        [TestCase("  /files/a.png  ", "https://involver.tw/files/a.png")]
        public void ToAbsoluteUrl_WithValidUrl_ReturnsAbsoluteUrl(string url, string expected)
        {
            Assert.That(PageMetaBuilder.ToAbsoluteUrl(url, BaseUrl), Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("javascript:alert(1)")]
        [TestCase("data:image/png;base64,AAAA")]
        [TestCase("cover.png")]
        public void ToAbsoluteUrl_WithUnusableUrl_ReturnsNull(string? url)
        {
            Assert.That(PageMetaBuilder.ToAbsoluteUrl(url, BaseUrl), Is.Null);
        }

        [Test]
        public void Resolve_WithUnusableImage_UsesDefaultImage()
        {
            var meta = new PageMeta { ImageUrl = "javascript:alert(1)" };

            var result = PageMetaBuilder.Resolve(meta, "作品", BaseUrl, new PathString("/Novels/Details/5"), QueryString.Empty);

            Assert.That(result.ImageUrl, Is.EqualTo("https://involver.tw/images/og-default.png"));
        }

        [Test]
        public void Describe_WithHtml_ReturnsTruncatedPlainText()
        {
            var html = "<p>" + new string('字', 200) + "</p><script>alert(1)</script>";

            var result = PageMetaBuilder.Describe(html);

            Assert.Multiple(() =>
            {
                Assert.That(result, Does.Not.Contain("<"));
                Assert.That(result, Does.Not.Contain("alert"));
                Assert.That(result, Has.Length.EqualTo(PageMetaBuilder.DescriptionMaxLength + "...".Length));
            });
        }

        [Test]
        public void Describe_WithPrefix_KeepsPrefixAndLimitsTotalLength()
        {
            var html = "<p>" + new string('字', 200) + "</p>";

            var result = PageMetaBuilder.Describe("投票進行中：主角下一步｜", html);

            Assert.Multiple(() =>
            {
                Assert.That(result, Does.StartWith("投票進行中：主角下一步｜字"));
                Assert.That(result, Has.Length.EqualTo(PageMetaBuilder.DescriptionMaxLength + "...".Length));
            });
        }

        [Test]
        public void Describe_WhenPrefixIsTooLong_TruncatesPrefixAsPlainText()
        {
            var prefix = "投票進行中：<選項A>" + new string('字', 200);

            var result = PageMetaBuilder.Describe(prefix, "<p>內文</p>");

            Assert.Multiple(() =>
            {
                Assert.That(result, Does.StartWith("投票進行中：<選項A>字"));
                Assert.That(result, Does.Not.Contain("內文"));
                Assert.That(result, Has.Length.EqualTo(PageMetaBuilder.DescriptionMaxLength + "...".Length));
            });
        }

        [Test]
        public void Describe_WhenContentIsEmpty_ReturnsEmpty()
        {
            Assert.That(PageMetaBuilder.Describe((string?)null), Is.Empty);
        }
    }
}
