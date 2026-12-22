using System;
using System.Text;
using System.Xml.Linq;

using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ImagePlaceholder"/> 的測試
/// </summary>
[TestFixture]
public class ImagePlaceholderTests
{
    private const string DataUriPrefix = "data:image/svg+xml;base64,";

    [Test]
    public void Cover_WithSameWork_ReturnsSameImage()
    {
        Assert.That(ImagePlaceholder.Cover(true, 5), Is.EqualTo(ImagePlaceholder.Cover(true, 5)));
    }

    [Test]
    public void Cover_WithNovelAndArticle_UsesDifferentSeeds()
    {
        Assert.That(ImagePlaceholder.Cover(true, 5), Is.Not.EqualTo(ImagePlaceholder.Cover(false, 5)));
        Assert.That(ImagePlaceholder.Cover(true, 5), Is.Not.EqualTo(ImagePlaceholder.Cover(true, 6)));
    }

    [Test]
    public void Cover_WithSize_ReturnsValidSvgOfThatSize()
    {
        var svg = DecodeSvg(ImagePlaceholder.Cover(false, 5, 1200, 600));

        Assert.That(svg.Attribute("width")?.Value, Is.EqualTo("1200"));
        Assert.That(svg.Attribute("height")?.Value, Is.EqualTo("600"));
    }

    [TestCase(null)]
    [TestCase("")]
    public void CoverOrDefault_WhenNoImage_ReturnsPlaceholder(string? imageUrl)
    {
        Assert.That(ImagePlaceholder.CoverOrDefault(imageUrl, true, 7), Is.EqualTo(ImagePlaceholder.Cover(true, 7)));
    }

    [Test]
    public void CoverOrDefault_WithImage_ReturnsImage()
    {
        Assert.That(ImagePlaceholder.CoverOrDefault("https://example.com/a.jpg", true, 7), Is.EqualTo("https://example.com/a.jpg"));
    }

    [Test]
    public void Identicon_WithSameUser_ReturnsSameImage()
    {
        const string userId = "00000000-de00-0000-0000-000000000001";

        Assert.That(ImagePlaceholder.Identicon(userId), Is.EqualTo(ImagePlaceholder.Identicon(userId)));
    }

    [Test]
    public void Identicon_WithDifferentUsers_ReturnsDifferentImages()
    {
        Assert.That(
            ImagePlaceholder.Identicon("00000000-de00-0000-0000-000000000001"),
            Is.Not.EqualTo(ImagePlaceholder.Identicon("00000000-de00-0000-0000-000000000002")));
    }

    [Test]
    public void Identicon_WithUserId_ReturnsValidSvgWithoutUserId()
    {
        const string userId = "00000000-de00-0000-0000-000000000001";
        var uri = ImagePlaceholder.Identicon(userId);
        var svg = DecodeSvg(uri);

        Assert.That(svg.Name.LocalName, Is.EqualTo("svg"));
        Assert.That(svg.ToString(), Does.Not.Contain(userId));
    }

    [TestCase(null)]
    [TestCase("")]
    public void Identicon_WhenNoUserId_ReturnsStaticAvatar(string? userId)
    {
        Assert.That(ImagePlaceholder.Identicon(userId), Is.EqualTo(ImagePlaceholder.Avatar));
    }

    [TestCase(null)]
    [TestCase("")]
    public void AvatarOrDefault_WhenNoImage_ReturnsIdenticon(string? imageUrl)
    {
        Assert.That(ImagePlaceholder.AvatarOrDefault(imageUrl, "u1"), Is.EqualTo(ImagePlaceholder.Identicon("u1")));
    }

    [Test]
    public void AvatarOrDefault_WithImage_ReturnsImage()
    {
        Assert.That(ImagePlaceholder.AvatarOrDefault("https://example.com/a.png", "u1"), Is.EqualTo("https://example.com/a.png"));
    }

    /// <summary>
    /// 解開 data URI，並確認內容是合法的 XML
    /// </summary>
    /// <param name="dataUri">SVG 的 data URI</param>
    /// <returns>SVG 根元素</returns>
    private static XElement DecodeSvg(string dataUri)
    {
        Assert.That(dataUri, Does.StartWith(DataUriPrefix));
        var xml = Encoding.UTF8.GetString(Convert.FromBase64String(dataUri[DataUriPrefix.Length..]));
        return XElement.Parse(xml);
    }
}
