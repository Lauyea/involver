using DataAccess.Models.ArticleModel;

using Involver.Extensions;

using Microsoft.EntityFrameworkCore;

namespace Involver.Helpers;

/// <summary>
/// 文章列表的純文字預覽：查詢只取內文開頭一段，不讀整篇
/// </summary>
public static class ArticlePreviewHelper
{
    /// <summary>
    /// 從內文開頭取多少字來做預覽。內文開頭可能是很長的標籤（例如圖片），所以比預覽的字數多取一些
    /// </summary>
    public const int SourceLength = 2000;

    /// <summary>
    /// 用內文開頭一段產生預覽。開頭一段幾乎都是標籤、湊不滿預覽字數時（很少見），只為這幾篇再讀一次整篇內文
    /// </summary>
    /// <param name="articles">文章查詢，補讀整篇內文時使用</param>
    /// <param name="contentHeads">文章 ID → 內文開頭 <see cref="SourceLength"/> 個字（可能在標籤中間截斷）</param>
    /// <param name="previewLength">預覽最多幾個字</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>文章 ID → 預覽，和用整篇內文產生的相同</returns>
    public static async Task<Dictionary<int, string>> BuildAsync(
        IQueryable<Article> articles,
        IReadOnlyDictionary<int, string> contentHeads,
        int previewLength,
        CancellationToken cancellationToken)
    {
        var previews = contentHeads.ToDictionary(h => h.Key, h => h.Value.ToPlainTextPreview(previewLength));

        // 預覽超過上限時結尾會加上「...」，所以長度沒有超過就表示開頭一段的文字不夠
        var needFullContent = contentHeads
            .Where(h => h.Value?.Length >= SourceLength && previews[h.Key].Length <= previewLength)
            .Select(h => h.Key)
            .ToList();
        if (needFullContent.Count == 0)
        {
            return previews;
        }

        var contents = await articles
            .Where(a => needFullContent.Contains(a.ArticleID))
            .Select(a => new { a.ArticleID, a.Content })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        foreach (var item in contents)
        {
            previews[item.ArticleID] = item.Content.ToPlainTextPreview(previewLength);
        }

        return previews;
    }
}
