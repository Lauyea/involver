using DataAccess.Common;
using DataAccess.Models.Recommendation;

using Involver.Models.ViewModels.Lists;

using NUnit.Framework;

namespace InvolverTest.Models;

/// <summary>
/// 作品列表一列的顯示資料的測試
/// </summary>
[TestFixture]
public class WorkListItemViewModelTests
{
    [TestCase("https://i.imgur.com/Yd29sia.jpg", "https://i.imgur.com/Yd29sial.jpg")]
    [TestCase("https://example.test/cover.jpg", "https://example.test/cover.jpg")]
    public void CoverUrl_WithImage_UsesImgurThumbnail(string imageUrl, string expected)
    {
        var item = new WorkListItemViewModel { ContentType = RecommendationContentType.Novel, Id = 1, Title = "小說", AuthorId = "author", AuthorName = "作者", ImageUrl = imageUrl };

        Assert.That(item.CoverUrl, Is.EqualTo(expected));
    }
}