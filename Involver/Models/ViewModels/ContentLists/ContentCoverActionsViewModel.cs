using DataAccess.Models.Recommendation;

namespace Involver.Models.ViewModels.ContentLists;

/// <summary>
/// 列表頁（/Novels、/Articles）封面右上角的「稍後觀看」與「加入清單」按鈕（_ContentCoverActionsPartial）
/// </summary>
public class ContentCoverActionsViewModel
{
    /// <summary>
    /// 作品類型
    /// </summary>
    public RecommendationContentType ContentType { get; init; }

    /// <summary>
    /// 作品 ID
    /// </summary>
    public int ContentId { get; init; }

    /// <summary>
    /// 作品標題（對話框標題、狀態訊息與按鈕的 aria-label 用）
    /// </summary>
    public string Title { get; init; }
}
