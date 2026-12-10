using DataAccess.Common;

namespace Involver.Models.ViewModels.Profiles;

/// <summary>
/// 讀者自己選的選項在投票裡的結果（Issue #299）。用「被選中／另一種可能」，不用勝負的說法
/// </summary>
public enum ParticipationOutcome
{
    /// <summary>
    /// 投票進行中
    /// </summary>
    InProgress,

    /// <summary>
    /// 已結束，自己的選項被選中
    /// </summary>
    Chosen,

    /// <summary>
    /// 已結束，自己的選項和其他選項一樣多票
    /// </summary>
    Tied,

    /// <summary>
    /// 已結束，自己的選項沒被選中，成了另一種可能
    /// </summary>
    OtherPossibility,
}

/// <summary>
/// 投票進行中時，自己的選項目前的情勢（平等模式比票數，自由模式比 In 幣，和章節頁投票區塊的說法一致）
/// </summary>
public enum ParticipationStanding
{
    /// <summary>
    /// 目前最多人選
    /// </summary>
    Most,

    /// <summary>
    /// 和其他選項一樣多
    /// </summary>
    Even,

    /// <summary>
    /// 還差一些
    /// </summary>
    Behind,
}

/// <summary>
/// 結果後面接著的一段連結，例如「寫進了第 3 集」。依序以「→」串起來，
/// 之後的影響回流（例如「主線第 M 章引用了這個結果」）也加在同一個清單後面
/// </summary>
/// <param name="Text">顯示文字</param>
/// <param name="Url">連結</param>
/// <param name="Icon">Font Awesome 圖示；null 時不顯示圖示</param>
public sealed record ParticipationTrailStep(string Text, string Url, string Icon = null);

/// <summary>
/// 「我的參與」頂部的身分說明，例如「你是《系列》的核心讀者」
/// </summary>
/// <param name="Text">說明文字</param>
/// <param name="Icon">Font Awesome 圖示</param>
/// <param name="Url">連結；null 時不連結</param>
public sealed record ParticipationIdentityViewModel(string Text, string Icon, string Url = null);

/// <summary>
/// 「我的參與」的一列：一次投票裡自己投的那一票與結果
/// </summary>
public class ParticipationRowViewModel
{
    /// <summary>投票 ID</summary>
    public int VotingId { get; init; }

    /// <summary>投票標題</summary>
    public string VotingTitle { get; init; }

    /// <summary>投票模式</summary>
    public PolicyType Policy { get; init; }

    /// <summary>作品 ID</summary>
    public int NovelId { get; init; }

    /// <summary>作品標題</summary>
    public string NovelTitle { get; init; }

    /// <summary>投票所在的章節 ID</summary>
    public int EpisodeId { get; init; }

    /// <summary>投票所在的章節是第幾集（已發布、未刪除的章節依序編號）</summary>
    public int EpisodeNumber { get; init; }

    /// <summary>章節標題</summary>
    public string EpisodeTitle { get; init; }

    /// <summary>自己選的選項</summary>
    public string OptionContent { get; init; }

    /// <summary>投入的 In 幣；免費投票為 0</summary>
    public decimal Coins { get; init; }

    /// <summary>投票時間（UTC）；舊票為 null</summary>
    public DateTime? VotedAt { get; init; }

    /// <summary>結果</summary>
    public ParticipationOutcome Outcome { get; init; }

    /// <summary>投票進行中時自己的選項目前的情勢；已結束時為 null</summary>
    public ParticipationStanding? Standing { get; init; }

    /// <summary>
    /// <see cref="ParticipationStanding.Behind"/> 時還差多少：平等模式是票數，自由模式是 In 幣
    /// </summary>
    public decimal Gap { get; init; }

    /// <summary>
    /// 結果後面接著的連結（影響回流）：被選中且作者標記了下一集時是「寫進了第 N 集」。
    /// 擴充點：其他影響（例如 #340 的主線引用）依序加在後面，畫面在 <c>_ParticipationOutcomePartial</c> 用「→」串起來
    /// </summary>
    public List<ParticipationTrailStep> Trail { get; init; } = [];
}

/// <summary>
/// 「我的參與」頁面
/// </summary>
public class ParticipationPageViewModel
{
    /// <summary>
    /// 頂部的身分說明。擴充點：#340 的核心讀者身分加在這裡；沒有時不顯示這個區塊
    /// </summary>
    public List<ParticipationIdentityViewModel> Identities { get; init; } = [];

    /// <summary>
    /// 投過的投票，依投票時間由新到舊
    /// </summary>
    public List<ParticipationRowViewModel> Rows { get; init; } = [];
}
