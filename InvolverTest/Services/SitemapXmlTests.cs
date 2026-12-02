using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

using Involver.Services.Sitemap;

using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// sitemap XML：網址要是完整網址、lastmod 是日期，超過上限要改用 sitemap index
    /// </summary>
    [TestFixture]
    public class SitemapXmlTests
    {
        private const string BaseUrl = "https://involver.tw";

        private static readonly XNamespace Ns = SitemapXml.Namespace;

        [Test]
        public void BuildRoot_WithinLimit_ReturnsUrlSetWithAbsoluteUrls()
        {
            var entries = new[]
            {
                new SitemapEntry("/", null),
                new SitemapEntry("/Episodes/Details?id=5", new DateTime(2026, 11, 30, 23, 59, 0)),
            };

            var document = Parse(SitemapXml.BuildRoot(BaseUrl, entries));

            Assert.That(document.Root!.Name, Is.EqualTo(Ns + "urlset"));
            var urls = document.Root.Elements(Ns + "url").ToList();
            Assert.That(urls.Select(u => u.Element(Ns + "loc")!.Value), Is.EqualTo(new[]
            {
                "https://involver.tw/",
                "https://involver.tw/Episodes/Details?id=5",
            }));
            Assert.That(urls[0].Element(Ns + "lastmod"), Is.Null);
            Assert.That(urls[1].Element(Ns + "lastmod")!.Value, Is.EqualTo("2026-11-30"));
        }

        [Test]
        public void BuildRoot_OverLimit_ReturnsSitemapIndexListingEachPage()
        {
            var entries = Enumerable.Range(1, 5)
                .Select(i => new SitemapEntry($"/Novels/Details/{i}", new DateTime(2026, 11, i)))
                .ToList();

            var document = Parse(SitemapXml.BuildRoot(BaseUrl, entries, pageSize: 2));

            Assert.That(document.Root!.Name, Is.EqualTo(Ns + "sitemapindex"));
            var sitemaps = document.Root.Elements(Ns + "sitemap").ToList();
            Assert.That(sitemaps.Select(s => s.Element(Ns + "loc")!.Value), Is.EqualTo(new[]
            {
                "https://involver.tw/sitemap-1.xml",
                "https://involver.tw/sitemap-2.xml",
                "https://involver.tw/sitemap-3.xml",
            }));
            // 每一頁的 lastmod 是該頁最新的更新時間
            Assert.That(sitemaps.Select(s => s.Element(Ns + "lastmod")!.Value), Is.EqualTo(new[]
            {
                "2026-11-02",
                "2026-11-04",
                "2026-11-05",
            }));
        }

        [Test]
        public void BuildPage_WithValidPage_ReturnsEntriesOfThatPage()
        {
            var entries = Enumerable.Range(1, 5)
                .Select(i => new SitemapEntry($"/Novels/Details/{i}", null))
                .ToList();

            var document = Parse(SitemapXml.BuildPage(BaseUrl, entries, page: 3, pageSize: 2)!);

            Assert.That(document.Root!.Elements(Ns + "url").Select(u => u.Element(Ns + "loc")!.Value), Is.EqualTo(new[]
            {
                "https://involver.tw/Novels/Details/5",
            }));
        }

        [TestCase(0)]
        [TestCase(4)]
        public void BuildPage_WhenPageOutOfRange_ReturnsNull(int page)
        {
            var entries = Enumerable.Range(1, 5)
                .Select(i => new SitemapEntry($"/Novels/Details/{i}", null))
                .ToList();

            Assert.That(SitemapXml.BuildPage(BaseUrl, entries, page, pageSize: 2), Is.Null);
        }

        [Test]
        public void BuildRoot_WithNoEntries_ReturnsEmptyUrlSet()
        {
            var document = Parse(SitemapXml.BuildRoot(BaseUrl, Array.Empty<SitemapEntry>()));

            Assert.That(document.Root!.Name, Is.EqualTo(Ns + "urlset"));
            Assert.That(document.Root.Elements(), Is.Empty);
        }

        [Test]
        public void ResolveBaseUrl_WhenConfigured_UsesConfiguredValueWithoutTrailingSlash()
        {
            var request = CreateRequest("http", "localhost:5000");

            var baseUrl = SitemapXml.ResolveBaseUrl(" https://involver.tw/ ", request);

            Assert.That(baseUrl, Is.EqualTo("https://involver.tw"));
        }

        [Test]
        public void ResolveBaseUrl_WhenNotConfigured_UsesRequestSchemeAndHost()
        {
            var request = CreateRequest("https", "involver.tw");

            var baseUrl = SitemapXml.ResolveBaseUrl(null!, request);

            Assert.That(baseUrl, Is.EqualTo("https://involver.tw"));
        }

        [Test]
        public void ResolveBaseUrl_WhenProxyForwardedHttps_UsesHttps()
        {
            var request = CreateRequest("http", "involver.tw");
            request.Headers["X-Forwarded-Proto"] = "https";

            var baseUrl = SitemapXml.ResolveBaseUrl(string.Empty, request);

            Assert.That(baseUrl, Is.EqualTo("https://involver.tw"));
        }

        /// <summary>
        /// 把產生的 XML 解析成文件
        /// </summary>
        private static XDocument Parse(byte[] content)
        {
            using var stream = new MemoryStream(content);
            return XDocument.Load(stream);
        }

        /// <summary>
        /// 建立指定 scheme 與 host 的 request
        /// </summary>
        private static HttpRequest CreateRequest(string scheme, string host)
        {
            var context = new DefaultHttpContext();
            context.Request.Scheme = scheme;
            context.Request.Host = new HostString(host);
            return context.Request;
        }
    }
}
