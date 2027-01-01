using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;

using Involver.Extensions;
using Involver.Helpers;

using InvolverTest.Infrastructure;

using NUnit.Framework;

namespace InvolverTest.Helpers;

/// <summary>
/// <see cref="ArticlePreviewHelper"/> 的測試：只用內文開頭一段，結果也要和用整篇內文產生的相同
/// </summary>
[TestFixture]
public class ArticlePreviewHelperTests
{
    private const int PreviewLength = 20;

    private static readonly string LongTag = $"<img alt=\"{new string('a', ArticlePreviewHelper.SourceLength)}\">";

    /// <summary>
    /// 內文：短的、開頭就夠長的、開頭都是標籤的、開頭一段的文字剛好是預覽字數而後面還有的
    /// </summary>
    private static readonly string[] Contents =
    [
        "<p>短文</p>",
        $"<p>{new string('字', 3000)}</p>",
        $"{LongTag}<p>{new string('後', 50)}</p>",
        $"<p>{new string('剛', PreviewLength)}</p>{LongTag}<p>後面還有</p>",
    ];

    [TestCaseSource(nameof(Contents))]
    public async Task BuildAsync_WithContentHead_ReturnsSameAsFullContent(string content)
    {
        using var database = new SqliteTestDatabase();
        await using var context = database.CreateContext();
        context.Users.Add(new InvolverUser { Id = "author", UserName = "author" });
        context.Profiles.Add(new Profile { ProfileID = "author", UserName = "author", SeqNo = 1 });
        context.Articles.Add(new Article { ArticleID = 1, Title = "文章", Content = content, ProfileID = "author", Type = ArticleType.General });
        await context.SaveChangesAsync();
        var head = context.Articles.Select(a => a.Content!.Substring(0, ArticlePreviewHelper.SourceLength)).Single();

        var previews = await ArticlePreviewHelper.BuildAsync(
            context.Articles, new Dictionary<int, string> { [1] = head }, PreviewLength, CancellationToken.None);

        Assert.That(previews[1], Is.EqualTo(content.ToPlainTextPreview(PreviewLength)));
    }
}
