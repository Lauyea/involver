using DataAccess.Common;

namespace Involver.Models.ViewModels.Api;

/// <summary>
/// 投票的摘要（Issue #426）：評論裡的投票區塊，以及章節頁的安價與投票列表。完整的選項由投票對話框另外載入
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

    /// <summary>
    /// 簡易結果，只給評論裡的投票區塊（Issue #487）。還在投票、目前的使用者還沒投（包含未登入）時為 null，不能透露各選項的票數
    /// </summary>
    public VotingResultsDto Results { get; set; }
}

/// <summary>
/// 評論裡的簡易投票結果（Issue #487）。百分比由前端用投票卡片的算法計算：平等看票數，自由看 In 幣
/// </summary>
public class VotingResultsDto
{
    /// <summary>
    /// 投票模式
    /// </summary>
    public PolicyType Policy { get; set; }

    /// <summary>
    /// 全部選項的票數，不含撤銷的票
    /// </summary>
    public int TotalNumber { get; set; }

    /// <summary>
    /// 全部選項的 In 幣
    /// </summary>
    public decimal TotalCoins { get; set; }

    /// <summary>
    /// 要列出的選項：4 個以內依原本的順序全部列出，超過時只列最高的 3 個
    /// </summary>
    public List<VotingResultOptionDto> Options { get; set; } = [];

    /// <summary>
    /// 沒有列出的選項有幾個
    /// </summary>
    public int HiddenOptionsCount { get; set; }
}

/// <summary>
/// 簡易投票結果的一個選項（Issue #487）
/// </summary>
public class VotingResultOptionDto
{
    /// <summary>
    /// 選項 ID
    /// </summary>
    public int OptionId { get; set; }

    /// <summary>
    /// 選項內容
    /// </summary>
    public string Content { get; set; }

    /// <summary>
    /// 票數，不含撤銷的票
    /// </summary>
    public int VotesCount { get; set; }

    /// <summary>
    /// 投入的 In 幣
    /// </summary>
    public decimal TotalCoins { get; set; }

    /// <summary>
    /// 目前的使用者是不是投這個選項
    /// </summary>
    public bool IsMine { get; set; }

    /// <summary>
    /// 投票已經截止，而且這個選項勝出；平手時每個都是
    /// </summary>
    public bool IsWinner { get; set; }
}
