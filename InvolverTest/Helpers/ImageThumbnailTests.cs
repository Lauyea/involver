using Involver.Helpers;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ImageThumbnail"/> 的測試
/// </summary>
[TestFixture]
public class ImageThumbnailTests
{
    [TestCase("https://i.imgur.com/Yd29sia.jpg", "https://i.imgur.com/Yd29sial.jpg")]
    [TestCase("https://i.imgur.com/RYUibm8.png", "https://i.imgur.com/RYUibm8l.png")]
    [TestCase("http://i.imgur.com/abcde.JPEG", "http://i.imgur.com/abcdel.JPEG")]
    [TestCase("https://i.imgur.com/Yd29sia.webp?maxwidth=800", "https://i.imgur.com/Yd29sial.webp?maxwidth=800")]
    public void Imgur_WithStaticImgurImage_ReturnsLargeThumbnail(string imageUrl, string expected)
    {
        Assert.That(ImageThumbnail.Imgur(imageUrl), Is.EqualTo(expected));
    }

    [Test]
    public void Imgur_WithSize_UsesGivenSize()
    {
        Assert.That(ImageThumbnail.Imgur("https://i.imgur.com/Yd29sia.jpg", 'm'), Is.EqualTo("https://i.imgur.com/Yd29siam.jpg"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://example.com/Yd29sia.jpg")]
    [TestCase("https://i.imgur.com/Yd29sia.gif")]
    [TestCase("https://i.imgur.com/Yd29sia.mp4")]
    [TestCase("https://i.imgur.com/Yd29sial.jpg")]
    [TestCase("https://imgur.com/Yd29sia")]
    [TestCase("https://i.imgur.com/a/Yd29sia.jpg")]
    public void Imgur_WhenNotStaticImgurImage_ReturnsSameUrl(string? imageUrl)
    {
        Assert.That(ImageThumbnail.Imgur(imageUrl), Is.EqualTo(imageUrl));
    }
}
