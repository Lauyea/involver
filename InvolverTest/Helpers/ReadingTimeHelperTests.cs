using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ReadingTimeHelper"/> 的測試
/// </summary>
[TestFixture]
public class ReadingTimeHelperTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("<p> </p>")]
    public void GetMinutes_WhenNoText_ReturnsZero(string html)
    {
        Assert.That(ReadingTimeHelper.GetMinutes(html), Is.EqualTo(0));
    }

    [Test]
    public void GetMinutes_WithShortText_ReturnsAtLeastOneMinute()
    {
        Assert.That(ReadingTimeHelper.GetMinutes("<p>短短一句話。</p>"), Is.EqualTo(1));
    }

    [Test]
    public void GetMinutes_WithLongText_RoundsUpByCharactersPerMinute()
    {
        // 標籤不算字數：一分鐘的字數再多一個字，要進位成 2 分鐘
        var html = $"<p>{new string('字', ReadingTimeHelper.CharactersPerMinute)}</p><p>字</p>";

        Assert.That(ReadingTimeHelper.GetMinutes(html), Is.EqualTo(2));
    }
}
