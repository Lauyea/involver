namespace Involver.Models.ViewModels;

/// <summary>
/// 章節頁的上一章、目錄、下一章導覽（_ReaderNavPartial）。正文結尾與留言區後面各放一個（Issue #403）
/// </summary>
/// <param name="NovelId">作品 ID，用來連到章節目錄</param>
/// <param name="Previous">上一章；這是第一章時為 null</param>
/// <param name="Next">下一章；這是最新一章時為 null</param>
/// <param name="AriaLabel">導覽的無障礙名稱；同一頁有兩個導覽時要分得出來</param>
public sealed record ReaderNavViewModel(
    int NovelId,
    ReaderNavViewModel.EpisodeLink Previous,
    ReaderNavViewModel.EpisodeLink Next,
    string AriaLabel)
{
    /// <summary>
    /// 導覽連到的章節
    /// </summary>
    /// <param name="EpisodeId">章節 ID</param>
    /// <param name="Title">章節標題</param>
    public sealed record EpisodeLink(int EpisodeId, string Title);
}
