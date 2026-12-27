namespace Involver.Models.ViewModels.Api;

/// <summary>
/// 投票的摘要（Issue #426）：評論裡的投票區塊，以及章節頁的安價與投票列表。選項與結果由投票對話框另外載入
/// </summary>
public class VotingSummaryDto
{
    /// <summary>
    /// 投票 ID
    /// </summary>
    public int VotingId { get; set; }

    /// <summary>
    /// 投票所在的評論 ID；章節投票為 null
    /// </summary>
    public int? CommentId { get; set; }

    /// <summary>
    /// 投票標題
    /// </summary>
    public string Title { get; set; }

    /// <summary>
    /// 是否還能投票
    /// </summary>
    public bool IsOpen { get; set; }

    /// <summary>
    /// 截止條件，例如「2026/12/24 18:00 截止」「滿 10 票截止」；限時投票沒有期限時是空字串
    /// </summary>
    public string ClosingText { get; set; }

    /// <summary>
    /// 距離截止還有幾毫秒，倒數用；已經截止，或不是限時投票時為 null
    /// </summary>
    public long? RemainingMilliseconds { get; set; }

    /// <summary>
    /// 目前的票數，不含撤銷的票
    /// </summary>
    public int VotesCount { get; set; }

    /// <summary>
    /// 目前的使用者投過了沒有；未登入時為 null，不顯示
    /// </summary>
    public bool? HasVoted { get; set; }
}
