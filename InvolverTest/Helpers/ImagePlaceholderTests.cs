using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ImagePlaceholder"/> 的測試
/// </summary>
[TestFixture]
public class ImagePlaceholderTests
{
    [Test]
    public void Cover_WithNovelAndArticle_UsesDifferentSeeds()
    {
        Assert.That(ImagePlaceholder.Cover(true, 5), Is.EqualTo("https://picsum.photos/seed/involver-n5/600/400?grayscale"));
        Assert.That(ImagePlaceholder.Cover(false, 5, 1200, 600), Is.EqualTo("https://picsum.photos/seed/involver-a5/1200/600?grayscale"));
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
}
