using System.Linq;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="RenderedContentCache"/> 的測試：結果和直接計算的相同、內文改了不會讀到舊的、總大小有上限
/// </summary>
[TestFixture]
public class RenderedContentCacheTests
{
    private const string Content = "<h2>第一章</h2>\r\n<p onclick=\"a()\">內文</p><img src=\"https://involver.tw/a.png\"><script>a()</script>";

    private RenderedContentCache _cache = null!;

    [SetUp]
    public void SetUp() => _cache = new RenderedContentCache();

    [TearDown]
    public void TearDown() => _cache.Dispose();

    [Test]
    public void GetEpisode_FirstAndSecondTime_ReturnsSameAsSanitizer()
    {
        var expected = CustomHtmlSanitizer.SanitizeHtml(Content.Replace("\r\n", "<br />"));

        var first = _cache.GetEpisode(Content);
        var second = _cache.GetEpisode(Content);

        Assert.That(first.Html.ToString(), Is.EqualTo(expected));
        Assert.That(first.ReadingMinutes, Is.EqualTo(ReadingTimeHelper.GetMinutes(Content)));
        Assert.That(first.Toc, Is.Empty);
        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void GetArticle_AfterSameContentAsEpisode_ReturnsContentWithToc()
    {
        var expectedToc = TableOfContentsHelper.Generate(Content.Replace("\r\n", "<br />"), out var expectedHtml);

        var episode = _cache.GetEpisode(Content);
        var article = _cache.GetArticle(Content);

        Assert.That(article.Html.ToString(), Is.EqualTo(expectedHtml.ToString()));
        Assert.That(article.Html.ToString(), Is.Not.EqualTo(episode.Html.ToString()));
        Assert.That(article.Toc.Select(t => (t.Id, t.Text, t.Level)), Is.EqualTo(expectedToc.Select(t => (t.Id, t.Text, t.Level))));
    }

    [Test]
    public void GetEpisode_WhenContentChanges_ReturnsNewContent()
    {
        _cache.GetEpisode("<p>舊的</p>");

        Assert.That(_cache.GetEpisode("<p>新的</p>").Html.ToString(), Is.EqualTo("<p>新的</p>"));
    }

    [TestCase(null)]
    [TestCase("")]
    public void GetArticle_WhenContentIsNullOrEmpty_ReturnsEmptyAndDoesNotCache(string? content)
    {
        var rendered = _cache.GetArticle(content!);

        Assert.That(rendered.Html.ToString(), Is.Empty);
        Assert.That(rendered.Toc, Is.Empty);
        Assert.That(rendered.ReadingMinutes, Is.EqualTo(0));
        Assert.That(_cache.Count, Is.EqualTo(0));
    }

    [Test]
    public void GetEpisode_WithMoreContentThanLimit_KeepsTotalUnderLimit()
    {
        // 每份的文字就占 200,000 個位元組，上限最多放得下 20 份
        const int contentLength = 100_000;
        var maxCount = (int)(RenderedContentCache.SizeLimitBytes / (contentLength * sizeof(char)));

        for (var i = 0; i < maxCount * 2; i++)
        {
            var content = i.ToString("D4") + new string('字', contentLength);
            Assert.That(_cache.GetEpisode(content).Html.ToString(), Is.EqualTo(content));
            Assert.That(_cache.Count, Is.LessThanOrEqualTo(maxCount));
        }
    }
}
