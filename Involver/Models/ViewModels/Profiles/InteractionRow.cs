namespace Involver.Models.ViewModels.Profiles;

/// <summary>
/// 個人頁「互動紀錄」一筆評論需要的欄位：所在的作品只取標題，不讀作品的內文
/// </summary>
public sealed class InteractionRow
{
    /// <summary>評論內容（HTML）</summary>
    public string Content { get; init; }

    /// <summary>評論是否被封鎖</summary>
    public bool Block { get; init; }

    /// <summary>評論的更新時間</summary>
    public DateTime UpdateTime { get; init; }

    /// <summary>所在的小說；評論不在小說頁時為 null</summary>
    public int? NovelID { get; init; }

    /// <summary>所在的章節；評論不在章節頁時為 null</summary>
    public int? EpisodeID { get; init; }

    /// <summary>所在的文章；評論不在文章頁時為 null</summary>
    public int? ArticleID { get; init; }

    /// <summary>所在作品的標題</summary>
    public string WorkTitle { get; init; }
}
