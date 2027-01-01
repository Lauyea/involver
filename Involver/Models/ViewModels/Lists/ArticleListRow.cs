using DataAccess.Models;

namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// /Articles 列表一筆文章需要的欄位：查詢只取這些，不讀整篇內文（Issue #357）
/// </summary>
public sealed class ArticleListRow
{
    /// <summary>文章 ID</summary>
    public int Id { get; init; }

    /// <summary>標題</summary>
    public string Title { get; init; }

    /// <summary>封面圖片網址</summary>
    public string ImageUrl { get; init; }

    /// <summary>作者 ID</summary>
    public string AuthorId { get; init; }

    /// <summary>作者名稱</summary>
    public string AuthorName { get; init; }

    /// <summary>標籤</summary>
    public List<Tag> Tags { get; init; } = [];

    /// <summary>更新時間</summary>
    public DateTime UpdateTime { get; init; }

    /// <summary>總觀看數</summary>
    public int Views { get; init; }

    /// <summary>留言數</summary>
    public int CommentCount { get; init; }

    /// <summary>內文開頭一段（長度見 ArticlePreviewHelper.SourceLength，可能在標籤中間截斷）</summary>
    public string ContentHead { get; init; }

    /// <summary>是否被封鎖</summary>
    public bool Blocked { get; init; }
}
