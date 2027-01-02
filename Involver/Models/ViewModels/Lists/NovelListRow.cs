using DataAccess.Models;

namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// /Novels 列表一部作品需要的欄位：查詢只取這些，不讀簡介（Issue #357）
/// </summary>
public sealed class NovelListRow
{
    /// <summary>小說 ID</summary>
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

    /// <summary>總 In 幣</summary>
    public decimal TotalCoins { get; init; }

    /// <summary>本月 In 幣</summary>
    public decimal MonthlyCoins { get; init; }

    /// <summary>是否已完結</summary>
    public bool Ended { get; init; }

    /// <summary>是否被封鎖</summary>
    public bool Blocked { get; init; }

    /// <summary>是不是私人房間</summary>
    public bool IsPrivate { get; init; }
}
