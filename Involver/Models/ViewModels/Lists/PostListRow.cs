namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// 只顯示標題的文章列表（公告、意見回饋、個人頁的追蹤文章）一筆需要的欄位：查詢只取這些，不讀內文
/// </summary>
public sealed class PostListRow
{
    /// <summary>文章 ID</summary>
    public int ArticleID { get; init; }

    /// <summary>標題</summary>
    public string Title { get; init; }

    /// <summary>作者名稱</summary>
    public string AuthorName { get; init; }

    /// <summary>更新時間</summary>
    public DateTime UpdateTime { get; init; }

    /// <summary>總觀看數</summary>
    public int TotalViews { get; init; }

    /// <summary>是否被封鎖</summary>
    public bool Block { get; init; }

    /// <summary>意見是否已採納；公告與一般文章不使用</summary>
    public bool? Accept { get; init; }
}
