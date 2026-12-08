using DataAccess.Common;

using Involver.Services.Recommendations;

namespace Involver.Models.ViewModels;

/// <summary>
/// 作品頁標題區的「投票進行中」卡片（Issue #296）：顯示最接近截止的一場，其餘只顯示場數
/// </summary>
public class NovelOpenVotingViewModel
{
    /// <summary>
    /// 投票 ID，連結的錨點用 <c>voting-{VotingId}</c>
    /// </summary>
    public int VotingId { get; init; }

    /// <summary>
    /// 投票標題
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 投票所在的章節 ID
    /// </summary>
    public int EpisodeId { get; init; }

    /// <summary>
    /// 投票所在的章節標題
    /// </summary>
    public string EpisodeTitle { get; init; }

    /// <summary>
    /// 剩餘時間或進度，例如「剩 3 天」、「12 / 50 人」（格式與首頁「投票進行中」相同）
    /// </summary>
    public string Remaining { get; init; }

    /// <summary>
    /// <see cref="Remaining"/> 前面的 Font Awesome 圖示：限時是沙漏、限值是 In 幣、其餘是人數
    /// </summary>
    public string RemainingIcon { get; init; }

    /// <summary>
    /// 是否即將截止（限時投票剩不到 24 小時）
    /// </summary>
    public bool Urgent { get; init; }

    /// <summary>
    /// 目前參與人數；<see cref="Remaining"/> 已經是人數（限量投票）時為 null，避免重複顯示
    /// </summary>
    public int? Participants { get; init; }

    /// <summary>
    /// 這部作品除了這一場之外，還有幾場進行中的投票
    /// </summary>
    public int MoreCount { get; init; }

    /// <summary>
    /// 由投票的欄位組出卡片
    /// </summary>
    /// <param name="votingId">投票 ID</param>
    /// <param name="title">投票標題</param>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="episodeTitle">章節標題</param>
    /// <param name="limit">投票的限制方式</param>
    /// <param name="deadLine">期限（伺服器當地時間）</param>
    /// <param name="totalNumber">目前參與人數</param>
    /// <param name="numberLimit">人數上限</param>
    /// <param name="totalCoins">目前投入的 In 幣</param>
    /// <param name="coinLimit">In 幣上限</param>
    /// <param name="openCount">這部作品進行中的投票總數（包含這一場）</param>
    /// <param name="nowLocal">現在時間（伺服器當地時間，與 <paramref name="deadLine"/> 相同）</param>
    /// <returns>卡片內容</returns>
    public static NovelOpenVotingViewModel Create(
        int votingId,
        string title,
        int episodeId,
        string episodeTitle,
        LimitType limit,
        DateTime? deadLine,
        int totalNumber,
        int? numberLimit,
        int totalCoins,
        int? coinLimit,
        int openCount,
        DateTime nowLocal)
    {
        var remaining = HomeFeedService.FormatRemaining(limit, deadLine, totalNumber, numberLimit, totalCoins, coinLimit, nowLocal);

        // 只有限時（剩餘時間）與限值（In 幣進度）的 Remaining 不是人數；其餘（限量、沒有設定上限）Remaining 本身就是人數
        var isTime = limit == LimitType.Time && deadLine != null;
        var isValue = limit == LimitType.Value && coinLimit != null;

        return new NovelOpenVotingViewModel
        {
            VotingId = votingId,
            Title = title,
            EpisodeId = episodeId,
            EpisodeTitle = episodeTitle,
            Remaining = remaining,
            RemainingIcon = isTime ? "fa-hourglass-half" : isValue ? "fa-coins" : "fa-users",
            Urgent = limit == LimitType.Time && deadLine is { } end && end - nowLocal < TimeSpan.FromDays(1),
            Participants = isTime || isValue ? totalNumber : null,
            MoreCount = Math.Max(0, openCount - 1),
        };
    }
}
